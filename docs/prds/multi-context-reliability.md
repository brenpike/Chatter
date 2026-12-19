# PRD: Multi-context relational reliability

**UI:** no

## Problem Statement

A modular monolith runs several modules in one host. Each module owns its own SQL database, with no foreign keys, transactions or distributed transaction across modules. Chatter cannot serve such a host today: the relational reliability pipeline (Unit of Work, Brokered Message Inbox, Brokered Message Outbox, Retention Purge) binds exactly one `DbContext` per host. Only one module can be made reliable; the rest would need a hand-written unit of work, inbox and outbox. (#556)

A downstream system needs this outcome to adopt Chatter. Seed issue #562.

## Solution

Chatter supports several modules in one host, each with its own `DbContext`. The Relational Reliability Registry maps command types to those contexts.

- **Multi-context reliability.** A host registers reliability per module: the module's `DbContext` and the commands it handles. This fills the Relational Reliability Registry. Before each handler runs, each core reliability behaviour calls the registry's `Select` with the command type and uses the ports it returns for the context the registry maps that type to: `UnitOfWorkBehavior` runs the handler inside that context's Unit of Work, `InboxBehavior` calls that context's inbox for a brokered message the Delivery Entry admits, and `OutboxProcessingBehavior` afterwards calls that context's `ProcessBatch` with the transaction id it reads from the `TransactionContext`. The registration registers each context's outbox as a drain target, read by the outbox drain when `EnableOutboxPollingProcessor` resolves true, and a Retention Purge for each context configured with retention.
- **Reliability Exemption.** The registration records commands a module exempts from reliability; on an exempt selection each core reliability behaviour only calls `next()`. The multi-context startup check refuses a command type read from a closed, non-keyed `IMessageHandler<T>` descriptor that the registration neither maps nor exempts, and `Select` refuses any other unmapped command at handle time.
- **Ports follow the open Unit of Work.** In multi-context mode `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` resolve to forwarding ports. Each forwards to the top open Unit of Work of its own DI scope on the calling flow's stack, skipping closed ones. With none, the outbox, router, inbox and processor refuse, and `IUnitOfWork` reaches the only registered context or refuses when more than one is registered. Outside any handler, the Context-Typed Unit of Work `IUnitOfWork<TContext>` opens a Unit of Work on the `TContext` it names.
- **No Cross-Context Dispatch.** `Select` throws `InvalidOperationException` for a command type the registry maps to one context when the calling flow descends from another context's open Unit of Work. Modules exchange such work as messages through the outbox (ADR-0045).
- **Delivery Entry per context.** `BeginReceiveAttempt` installs a fresh Delivery Entry before each receive attempt dispatches anything. `Admits(contextKey, message)` admits the first message instance per context key in that attempt, and the same instance again when presented again. `InboxBehavior` calls the selected context's `ReceiveViaInbox` when the entry admits the message under that context's key.
- **Unchanged by default.** Single-context hosts behave as today, with no schema change. The one registration change that reaches them is that `AddMessageBrokers` keeps a non-keyed `IOutboxProcessor` registered before it.

## User Stories

1. As a host developer, I want the reliability behaviours to use the unit of work, inbox and outbox of the `DbContext` the registration maps each command type to, so that I do not hand-write a unit of work, inbox and outbox per module.
2. As a host developer, I want to register reliability per module (a context and its commands, by assembly or one by one), so that I do not list every command by hand.
3. As a host developer, I want registration and startup to refuse a handled command that is neither mapped nor exempted, and a command mapped to two contexts, so that a setup mistake shows up before the first message.
4. As a host developer, I want to exempt commands from reliability in the registration, so that commands needing none can run.
5. As a handler author, I want an injected `IUnitOfWork`, inbox or outbox to forward to the top open Unit of Work of its own DI scope in the calling flow, so that existing handlers keep injecting the same ports.
6. As a developer writing an endpoint or a background job, I want a Context-Typed Unit of Work, so that I can send through a chosen module's outbox outside any handler.
7. As a host developer, I want an in-process dispatch, from inside one module's open Unit of Work, of a command mapped to another module's context refused, so that modules exchange such work as messages through the outbox.
8. As an operator, I want the outbox drain to read each module's outbox as its own drain target, applying the existing drain claim arbitration in that module's context's transaction (ADR-0035), and a Retention Purge for each module configured with retention.
9. As a host developer, I want, for a delivery whose handlers dispatch commands mapped to two modules, the inbox behaviour to pass the first command mapped to each module, when its handler context is an `IMessageBrokerContext`, to that module's inbox.
10. As an existing user with one `DbContext`, I want no change in behaviour or schema, so that upgrading is safe.
11. As a module owner, I want to move a module to its own host later without changing its messaging.

## Acceptance Criteria

- Two contexts, A and B, registered in one host: for a command type the registry maps to A, `Select` returns A's ports, `UnitOfWorkBehavior` runs the handler inside A's `ExecuteAsync`, `InboxBehavior` calls A's inbox for a brokered message the Delivery Entry admits under A's key, and `OutboxProcessingBehavior` calls A's outbox processor; for one mapped to B, the same holds with B's ports.
- For a brokered command the registry maps to B, `InboxBehavior` calls B's `ReceiveViaInbox`, not A's.
- With `EnableOutboxPollingProcessor` resolved true, the outbox drain reads A's and B's drain targets separately, and applies the Drain Claim and the processed stamp to each row it reads in that drain target's own context's transaction (ADR-0035).
- The multi-context registration refuses a command type mapped to two contexts, naming the command type and both contexts.
- The multi-context startup check refuses a command type read from a closed, non-keyed `IMessageHandler<T>` descriptor that the registration neither maps nor exempts, and `Select` refuses any other unmapped command at handle time. The multi-context registration refuses a command type both mapped and exempted.
- Registration refuses a host that uses the single-context registration and the multi-context registration together, and the refusal changes nothing in the service collection.
- On an exempt selection, `UnitOfWorkBehavior`, `InboxBehavior` and `OutboxProcessingBehavior` only call `next()`, and `UnitOfWorkBehavior` opens no Unit of Work.
- In multi-context mode, `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` resolve to forwarding ports, each forwarding to the top open Unit of Work of its own DI scope on the calling flow's stack, skipping closed ones. With none, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` refuse whatever the number of registered contexts, and `IUnitOfWork` reaches the only registered context or refuses when more than one is registered; each refusal names the registered contexts.
- `IUnitOfWork<A>`, called outside any handler, adopts the transaction its own A instance already holds or begins one, flushes A with `SaveChangesAsync`, and commits only a transaction it began.
- In multi-context mode, the forwarding `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` refuse a send when no Unit of Work of their own DI scope is open on the calling flow's stack, whatever the number of registered contexts.
- `Select` throws `InvalidOperationException` for a command type mapped to B when the calling flow descends from A's open Unit of Work, and returns A's ports for one mapped to A.
- For a delivered event whose handlers dispatch a command mapped to A and one mapped to B in one receive attempt, each with a handler context that is an `IMessageBrokerContext`, the Delivery Entry admits the first under A's key and the second under B's key, and `InboxBehavior` calls A's `ReceiveViaInbox` for the first and B's for the second.
- The multi-context registration configures retention per context and registers a Retention Purge only for a context configured with retention, over that context's own options; a purge pass with neither span set does nothing.
- A single-context host behaves as today, and its existing tests pass unchanged; no schema change is required of it. The one registration change that reaches it is that `AddMessageBrokers` keeps a non-keyed `IOutboxProcessor` registered before it.

## Implementation Decisions

- **Selection inside the behaviours.** The command pipeline cannot register a behaviour conditionally (ADR-0008), so each core reliability behaviour calls the Relational Reliability Registry's `Select` with the command type at handle time, as the document tier does with its container registry.
- **Registry shape.** The registry maps a command type to one context, or records it exempt. The host fills it per module; the command type is only the lookup key and the command carries nothing. The registry's key is designed so that a receiver can later be mapped to a context the same way, for the delivery boundary of #539, but this initiative maps commands only.
- **Registration surface.** One multi-context registration entry, grouped per context, offering selection by assembly (handled commands only) and by individual command type, plus an exemption list. It is called once per host, and a second call is refused. It is mutually exclusive with the single-context entry points, and its refusals are staged so that a refusal changes nothing (ADR-0032).
- **Ports.** The non-generic reliability ports forward to the top open Unit of Work of their own DI scope on the calling flow's stack, skipping closed ones; with none, the outbox, router, inbox and processor refuse, and `IUnitOfWork` reaches the only registered context or refuses when more than one is registered. A new public Context-Typed Unit of Work, `IUnitOfWork<TContext>`, opens a Unit of Work on the `TContext` it names, for code outside handlers.
- **Cross-Context Dispatch refused** (ADR-0045).
- **Delivery Entry** (ADR-0041). `BeginReceiveAttempt` installs a fresh entry per receive attempt, and `Admits` takes a context key.
- **Dispatch and retention per context.** The registration registers each context's outbox as a drain target. The outbox drain, registered only when `EnableOutboxPollingProcessor` resolves true, reads each drain target's unprocessed, due rows and claims and stamps them in that target's own context's transaction (ADR-0035). `ProcessBatch(batchId)` selects every unprocessed row with that batch id in the outbox it runs over. A Retention Purge exists only for a context configured with retention.
- **Ordering.** This initiative lands before bound receivers (#557), which builds on it.

## Testing Decisions

- Unit tests pin every registration and startup refusal, each naming what it refuses, and that a staged refusal leaves the service collection unchanged.
- Behaviour-level tests pin context selection, port forwarding, the exemption, the Cross-Context Dispatch refusal and the per-context Delivery Entry over in-memory or SQLite contexts.
- Integration tests over SQL Server with two databases prove that each context's Unit of Work, inbox and outbox write to that context's own database, and per-context drain claim arbitration.
- The existing single-context tests stay unchanged and green, as the regression oracle for "unchanged by default".

## Success Metrics

- The downstream modular monolith runs two or more modules, each with its own database, on Chatter's relational reliability with no hand-written unit of work, inbox or outbox.
- No existing single-context host needs a code or schema change to upgrade.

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
- The outbox batch processing of a command dispatched in process through the caller's DI scope, which stays as today (#561).
- Migrating or rewriting existing inbox rows.

## Further Notes

- **Versioning.** Expected additive (minor) bumps for `Chatter.MessageBrokers.Reliability.EntityFramework` and `Chatter.MessageBrokers`; the solution design confirms.
- **Downstream design notes.** The downstream system's own documents overstate ADR-0006's amendment as having rejected multiple contexts on cost; it rejected hoisting `TContext` to one entry point. Not a Chatter change.
