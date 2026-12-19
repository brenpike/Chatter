# PRD: Multi-context relational reliability

**UI:** no

## Problem Statement

A modular monolith runs several modules in one host. Each module owns its own SQL database, with no foreign keys, transactions or distributed transaction across modules. Chatter cannot serve such a host today: the relational reliability pipeline (Unit of Work, Brokered Message Inbox, Brokered Message Outbox, Retention Purge) binds exactly one `DbContext` per host. Only one module can be made reliable; the rest would need a hand-written unit of work, inbox and outbox. (#556)

A downstream system needs this outcome to adopt Chatter. Seed issue #562.

## Solution

A host registers reliability per module, each with its own `DbContext`. This PRD states what a host developer sees; the exact rules are in the [solution design][sd], cited by section.

- **Per-module registration.** `WithRelationalReliability(r => r.ForContext<TContext>(c => ...))` groups a module's `DbContext` with its commands: `HandledCommandsIn(assembly)` maps every handled command in an assembly, `Command<T>` maps one, `Exempt<T>` exempts one, and `WithRetention(options)` sets that module's retention ([Multi-context registration][sd-registration]).
- **Same ports in handlers.** `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` reach the module whose Unit of Work is running in the same DI scope ([Forwarding ports][sd-ports]).
- **Context-Typed Unit of Work.** Outside a handler, `IUnitOfWork<TContext>.ExecuteAsync` runs work on the module it names; the outbox drain, which the host enables, publishes what it stages ([Context-Typed Unit of Work contract][sd-typed]).
- **Modules exchange messages.** In-process dispatch of another module's command from inside a module's Unit of Work is refused (ADR-0045).
- **Unchanged by default.** Single-context hosts behave as today with no schema change, except that a host that registers its own non-keyed `IOutboxProcessor` before `AddMessageBrokers` now resolves it; to keep today's resolution, remove that registration ([Existing-path coverage][sd-existing]).

## User Stories

1. As a host developer, I want each module's commands to run on that module's Unit of Work, inbox and outbox, so that I do not hand-write them per module.
2. As a host developer, I want to register reliability per module, by assembly or per command.
3. As a host developer, I want setup mistakes refused at registration or startup, so that they show up before the first message.
4. As a host developer, I want to exempt commands that need no reliability.
5. As a handler author, I want the reliability ports I inject today to keep working.
6. As an existing user with one `DbContext`, I want no change in behaviour or schema, except that an `IOutboxProcessor` I register before `AddMessageBrokers` now resolves, which I remove to keep today's resolution.
7. As a developer writing an endpoint or background job, I want to send through a chosen module's outbox outside any handler, published by the outbox drain I enable.
8. As a host developer, I want in-process dispatch across modules refused, so that modules exchange such work as messages.
9. As an operator, I want each module's outbox drained on its own (ADR-0035) and each module's retention set on its own.
10. As a host developer, I want an event whose handlers dispatch commands of two modules recorded in each module's inbox.
11. As a module owner, I want to move a module to its own host later without changing its messaging.

## Acceptance Criteria

Modules A and B are registered with `ForContext<A>` and `ForContext<B>` in a host built with the Generic Host. Each refusal is an `InvalidOperationException` naming what it refuses ([Failure modes][sd-failure]).

- **AC-1: Each module's command uses its module's Unit of Work, inbox and outbox.** A command mapped to A runs its handler in a Unit of Work on A's `DbContext`, and its sends through the injected ports are staged in A's outbox table. As the first command mapped to A in a receive attempt, dispatched with the delivery's message broker context, its delivery is handled by A's inbox under that inbox's existing rules. Likewise for B ([Selection facet][sd-selection], [Delivery Entry contract][sd-entry], [Forwarding ports][sd-ports]; ADR-0046).
- **AC-2: An event fans out to commands of two modules.** When an event's handlers dispatch, in one receive attempt and with the delivery's message broker context, the first command mapped to A and the first mapped to B, A's inbox handles the delivery for the A command and B's for the B command. With a non-blank `MessageId`, each module's inbox table then holds its marker ([Delivery Entry contract][sd-entry]; ADR-0048).
- **AC-3: Per-module drain when enabled.** `EnableOutboxPollingProcessor` is off by default; `WithOutboxPollingProcessor` turns it on, and a value in the host's message broker configuration section is applied over that. When it resolves true, the drain reads A's and B's outbox tables in separate loops, arbitrating claims in each module's own database, and a drain denied a row's claim does not publish that row (ADR-0035). When false, no drain runs ([Outbox drain target][sd-drain]).
- **AC-4: Registration refusals leave the service collection unchanged.** `WithRelationalReliability` refuses a command mapped to two modules, naming it and both contexts; a command both mapped and exempted; a context in two `ForContext` groups; a host that also calls a single-context reliability entry point, in either order; and a second `WithRelationalReliability` call. A retention span outside its usable range is refused as today. After each refusal the service collection is unchanged (ADR-0032; [Multi-context registration][sd-registration]).
- **AC-5: Generic Host startup refusals.** Before any receiver, drain or Retention Purge starts, startup refuses: a reliability port replaced by a later registration, such as an `IOutboxProcessor` or `IBrokeredMessageOutbox` registered after `AddMessageBrokers`; a handled command neither mapped nor exempted; a context whose model maps no `InboxMessage` or no `OutboxMessage`; two contexts on one inbox or outbox table; and a routing slip registered before `WithRelationalReliability`. A refusal names no connection string. A provider built directly, without the Generic Host, is unsupported and gets only the handle-time refusals of an unmapped command and of AC-9 ([Startup checks][sd-startup]).
- **AC-6: Exemption.** A command listed with `Exempt<T>` runs its handler with no Unit of Work, inbox handling or outbox batch processing; a send its handler makes falls under AC-7 ([Sends outside a Unit of Work][sd-sends]).
- **AC-7: A send needs a running Unit of Work of the same DI scope.** With no Unit of Work of their DI scope running for the calling code, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages`, `IBrokeredMessageInbox` and `IOutboxProcessor` refuse, naming the registered contexts, whatever the number of modules. That includes a send from an event handler, from an exempt command, or from work that outlived its Unit of Work. `IUnitOfWork` then reaches the module of a one-module host and refuses with more than one ([Forwarding ports][sd-ports], [Sends outside a Unit of Work][sd-sends]; ADR-0047).
- **AC-8: `IUnitOfWork<TContext>` sends are published by the drain the host enables.** `IUnitOfWork<A>.ExecuteAsync`, called outside any handler, runs its work on A and starts no publication. With the drain enabled, A's drain loop publishes the rows it staged; with the drain off, they are unprocessed in A's outbox table after `ExecuteAsync` returns ([Context-Typed Unit of Work contract][sd-typed], [Outbox dispatch][sd-dispatch]).
- **AC-9: Cross-module in-process dispatch is refused.** Dispatching a command mapped to B in process from code running inside A's Unit of Work is refused, naming the command, B and A, before B's Unit of Work opens; a command mapped to A is not refused there. `IUnitOfWork<B>.ExecuteAsync` from inside A's Unit of Work is refused likewise ([Selection facet][sd-selection], [Context-Typed Unit of Work contract][sd-typed]; ADR-0045).
- **AC-10: Per-module retention.** `WithRetention(options)` sets that module's inbox deduplication window and registers its Retention Purge over those options. A module without it gets default options and no Retention Purge. A purge pass with neither span set deletes nothing ([Multi-context registration][sd-registration]).
- **AC-11: Single-context hosts.** A host on the single-context entry points keeps its registrations and schema, and its existing tests pass unchanged. The one behaviour change: a non-keyed `IOutboxProcessor` it registers before `AddMessageBrokers` now resolves, where today `OutboxProcessor` does; to keep today's resolution, remove that registration ([Existing-path coverage][sd-existing]).

## Implementation Decisions

- **Selection at handle time.** The pipeline cannot register a behaviour conditionally (ADR-0008), so it picks each command type's module at handle time, as the document tier does (ADR-0046). The registration key admits mapping receivers later, for #539; this initiative maps commands only.
- **Ports follow the running Unit of Work** (ADR-0047); inbox handling is per receive attempt and per module (ADR-0041, ADR-0048); cross-module dispatch is refused (ADR-0045); each module's outbox is drained on its own (ADR-0035). The single-context rule of ADR-0006 governs single-context mode only.
- **Registration.** One staged entry per host, exclusive with the single-context entry points (ADR-0032).
- **Ordering.** Lands before bound receivers (#557), which builds on it.

## Testing Decisions

- Unit tests pin each registration and startup refusal and that a registration refusal leaves the service collection unchanged.
- Behaviour tests over in-memory or SQLite contexts pin selection, port forwarding, exemption, the cross-module refusal and per-module inbox handling; SQL Server integration tests over two databases pin per-module writes and drain claim arbitration.
- Existing single-context tests stay unchanged and green; a new test pins the `IOutboxProcessor` registration change.

## Success Metrics

- The downstream modular monolith runs two or more modules, each with its own database, on Chatter's relational reliability with no hand-written unit of work, inbox or outbox.
- No existing single-context host needs a code or schema change to upgrade, except one that registers its own non-keyed `IOutboxProcessor` before `AddMessageBrokers`, which now resolves it; that host removes the registration to keep today's resolution.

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

[sd]: ../initiatives/multi-context-reliability/solution-design.md
[sd-selection]: ../initiatives/multi-context-reliability/solution-design.md#selection-facet
[sd-entry]: ../initiatives/multi-context-reliability/solution-design.md#delivery-entry-contract
[sd-registration]: ../initiatives/multi-context-reliability/solution-design.md#multi-context-registration
[sd-ports]: ../initiatives/multi-context-reliability/solution-design.md#forwarding-ports
[sd-typed]: ../initiatives/multi-context-reliability/solution-design.md#context-typed-unit-of-work-contract
[sd-drain]: ../initiatives/multi-context-reliability/solution-design.md#outbox-drain-target
[sd-dispatch]: ../initiatives/multi-context-reliability/solution-design.md#outbox-dispatch
[sd-sends]: ../initiatives/multi-context-reliability/solution-design.md#sends-outside-a-unit-of-work
[sd-startup]: ../initiatives/multi-context-reliability/solution-design.md#startup-checks
[sd-existing]: ../initiatives/multi-context-reliability/solution-design.md#existing-path-coverage
[sd-failure]: ../initiatives/multi-context-reliability/solution-design.md#failure-modes
