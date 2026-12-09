# Solution design: Modular monolith reliability

## Context and code truth

This design builds `docs/prds/modular-monolith-reliability.md` (issues #556, #557 and #558). Its terms are those of `src/Chatter.MessageBrokers/CONTEXT.md` and `src/Chatter.MessageBrokers.Reliability.EntityFramework/CONTEXT.md`.

**One bound `DbContext` per pipeline.** Every `TContext`-parameterized entry point in `src/Chatter.MessageBrokers.Reliability.EntityFramework/src/Chatter.MessageBrokers.Reliability.EntityFramework/Extensions.cs` (`WithUnitOfWorkBehavior<TContext>`, `WithInboxBehavior<TContext>`, `WithOutboxProcessingBehavior<TContext>`, `WithReliabilityRetention<TContext>`) calls `BindReliabilityContext<TContext>`. That method records a `ReliabilityContextBinding` singleton (`ReliabilityContextBinding.cs`) on first use and throws `InvalidOperationException` naming both contexts when a later call names another. Each entry point stages its mutations on a copy (`StageReliabilityRegistrations`) and reaches the caller's collection only through `CommitStagedRegistrations`, so a refusal leaves the collection unchanged (ADR-0032). The entry points register `IUnitOfWork` as `UnitOfWork<TContext>`, `IBrokeredMessageInbox` as `BrokeredMessageInbox<TContext>`, `IBrokeredMessageOutbox` as `BrokeredMessageOutbox<TContext>`, all scoped, and `IRouteBrokeredMessages` as `OutboxBrokeredMessageRouter`. They also register the three open-generic behaviours once, in the package-guaranteed order outbox processing, then Unit of Work, then inbox (`NormalizeReliabilityBehaviorOrder`).

**Unit of Work.** `UnitOfWork<TContext>` (`UnitOfWork.cs`) refuses a retrying execution strategy before beginning anything (ADR-0025). It begins a transaction or adopts the context's ambient one, and records ownership once in its private `UnitOfWorkTransaction` (`BegunHere`). It publishes the transaction into the `TransactionContext` container as `IPersistanceTransaction` and `"CurrentTransactionId"`, saves once, and commits, rolls back or disposes only a transaction it began. An indeterminate commit is reported as a failure (ADR-0028), and a rollback it owns clears the change tracker (ADR-0034).

**Core behaviours.** In `src/Chatter.MessageBrokers/src/Chatter.MessageBrokers/Reliability/`, `UnitOfWorkBehavior<TMessage>` takes `IUnitOfWork` and runs `next()` inside `ExecuteAsync` with the container's `TransactionContext`. `InboxBehavior<TMessage>` takes `IBrokeredMessageInbox` and calls `ReceiveViaInbox` only when `InboxDeliveryEntry.Admits(message)` is true. `OutboxProcessingBehavior<TMessage>` takes `IOutboxProcessor`, awaits `next()`, then calls `ProcessBatch` with the `"CurrentTransactionId"` it reads from the `TransactionContext`. All three are open generic over `ICommand`, and the pipeline runs them for every command, because it cannot register a behaviour conditionally (ADR-0008).

**Delivery Entry.** `InboxDeliveryEntry` (`Reliability/Inbox/InboxDeliveryEntry.cs`, internal) admits the first message it sees and only that one. `BrokeredMessageReceiver.BeginReceiveAttempt` (`Receiving/BrokeredMessageReceiver.cs`) installs a fresh one on the delivery's context before each Recovery attempt dispatches anything (ADR-0041). `ProcessMessageAsync` creates one `TransactionContext` per delivery, keyed by the receiver's `MessageReceiverPath`, and deserializes the payload once, before Recovery.

**Relational inbox key.** `InboxMessageConfiguration` keys `InboxMessage` on `MessageId` with `IsRequired()` and no configured length, and marks `ReceivedByInboxAtUtc` as the concurrency token. On SQL Server an unconfigured string key maps to `nvarchar(450)`. On SQLite it maps to `TEXT`, which has no length. `BrokeredMessageInbox<TContext>.ReceiveViaInbox` reads `messageBrokerContext.BrokeredMessage.MessageId` and claims before the handler, then stamps after it (ADR-0026, ADR-0033). `InMemoryBrokeredMessageInbox` reads the same id.

**Outbox staging.** `BrokeredMessageOutbox<TContext>.SendToOutbox` adds `OutboxMessage` rows to its own `TContext` and takes the `BatchId` from the `IPersistanceTransaction` it finds in the supplied `TransactionContext`. It never saves. The Unit of Work's single save commits the rows. `OutboxBrokeredMessageRouter` forwards a route to `IBrokeredMessageOutbox.SendToOutbox`.

**Outbox drain.** `BrokeredMessageOutboxProcessor` (`Reliability/Outbox/BrokeredMessageOutboxProcessor.cs`, internal `BackgroundService`) is registered once by `AddMessageBrokers` when `ReliabilityOptions.EnableOutboxPollingProcessor` is set. Each poll opens a scope, casts the resolved `IBrokeredMessageOutbox` to `IPollableOutboxStore`, and hands each row to the scope's `IOutboxProcessor`. `OutboxProcessor.Process` takes the Drain Claim (`TryClaimForDispatch`) as the first statement inside `((IUnitOfWork)outbox).ExecuteAsync`, so the claim is scoped to the transaction that publishes the row (ADR-0035).

**Retention Purge.** `ReliabilityRetentionPurgeService<TContext>` is added by `WithReliabilityRetention<TContext>` with the single `EntityFrameworkReliabilityOptions` singleton, which `SeedDefaultReliabilityRetention` seeds when no retention door has run.

**Event dispatch.** `EventDispatcher` (`src/Chatter.CQRS/src/Chatter.CQRS/Events/EventDispatcher.cs`, internal) resolves every `IMessageHandler<TMessage>` and awaits each in turn. The first one that throws ends the fan-out (ADR-0012).

**Receivers.** `ReceiverOptions` (`Receiving/ReceiverOptions.cs`) carries `MessageReceiverPath`, `SendingPath`, `InfrastructureType` and the other per-receiver settings, and no message type. `AddReceiver<TMessage>` and the `[BrokeredMessage]` scan both reach `AddReceiverImpl`, which registers the live options in the `DiscoveredReceiverRegistry` (`IDiscoveredReceiverRegistry`, public) and adds one hosted service per call. Several receivers per message type are therefore possible. The Message Brokers README says otherwise at `src/Chatter.MessageBrokers/src/README.md` lines 32 and 191. At receiver start, `MessageReceiverPath` is rewritten to the infrastructure's `PathBuilder.GetMessageReceivingPath(SendingPath, MessageReceiverPath)`.

**Azure Service Bus.** `AddTopicSubscription<TMessage>` (`ChatterAzureServiceBusExtensions.cs`, `TMessage : IEvent`) registers the raw subscription name as the receiver path and the topic as the sending path. `AzureServiceBusEntityPathBuilder` formats the receiving path as `<topic>/Subscriptions/<sub>`, which is the path a receiver holds once started. Azure Service Bus limits a `MessageId` to 128 characters.

**Document tier.** The Cosmos tier selects its container per command from its Document Reliability Registry (ADR-0008) and stamps a Co-Resident Inbox Marker keyed on the bare message id. `WithCosmosInbox` configures the standalone Cosmos inbox (ADR-0009). Multi-context support and receiver scoping for this tier are out of scope.

**ADRs relied on.** ADR-0006 (two-tier reliability), ADR-0008, ADR-0011 (context container unsynchronized), ADR-0012, ADR-0022 (registration factories open no scope), ADR-0025, ADR-0026, ADR-0028, ADR-0032, ADR-0033, ADR-0034, ADR-0035, ADR-0041, ADR-0044 (amended here) and ADR-0045. ADR-0027 Rule 1 governs every `INVARIANT:` comment the slices add. The project's production `InternalsVisibleTo` grants are recorded as debt in `src/Chatter.MessageBrokers/src/Chatter.MessageBrokers/Properties/AssemblyInfo.cs`, which asks for a published capability instead of a new grant. This design adds none.

## Components

- **Reliability Context Selection facet** (`Chatter.MessageBrokers`, new public). A facet that a reliability port may implement. Given a command type, it returns the context's ports, or reports the command exempt. Each core behaviour casts the port it was injected with and, when the cast succeeds, uses the selection. When it fails, the behaviour runs as today.
- **Per-context Delivery Entry** (`Chatter.MessageBrokers`, internal change). `InboxDeliveryEntry` admits the first message per context key in a receive attempt. A behaviour with no selection uses one fixed key.
- **Outbox drain targets** (`Chatter.MessageBrokers`, new public). A registration naming one outbox store to drain. The core drain runs one independent loop per registered target. With none registered it runs today's single loop over `IBrokeredMessageOutbox`.
- **Relational Reliability Registry** (`Chatter.MessageBrokers.Reliability.EntityFramework`, new internal). A singleton that maps command types to contexts, records exemptions, and lists the registered contexts.
- **Multi-context registration entry** (`Chatter.MessageBrokers.Reliability.EntityFramework`, new public). `WithRelationalReliability(...)` on `CommandPipelineBuilder`, grouped per context. It fills the registry and registers the per-context ports, drains and Retention Purges, the forwarding ports, the Context-Typed Units of Work and the multi-context startup check. It is staged per ADR-0032.
- **Forwarding ports** (`Chatter.MessageBrokers.Reliability.EntityFramework`, new internal). Multi-context implementations of `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` (through `OutboxBrokeredMessageRouter` for `IRouteBrokeredMessages`) and `IOutboxProcessor`. Each forwards to the open Unit of Work's context and implements the selection facet.
- **Open Unit of Work record** (`Chatter.MessageBrokers.Reliability.EntityFramework`, new internal, scoped). An immutable stack of the contexts whose Unit of Work is executing, held in an `AsyncLocal` on the scoped record: one value per call flow. A flow reads only its own value and the values it inherited from the flow that started it.
- **Context-Typed Unit of Work** (`IUnitOfWork<TContext>`, new public). A Unit of Work on one named context for code outside handlers.
- **Multi-context startup check** (`Chatter.MessageBrokers.Reliability.EntityFramework`, new internal). Refuses an unmapped, unexempted handled command and two contexts sharing one inbox table.
- **Handler filter** (`Chatter.CQRS`, new public type, internal dispatcher change). A filter that names an Event type and the handler types allowed for one dispatch. `EventDispatcher` applies it and spends it.
- **Receiver binding** (`Chatter.MessageBrokers`, new public). A bound-handler set on `ReceiverOptions`, new `AddReceiver<TMessage>` overloads that set it, and the message type recorded next to each receiver's options in the `DiscoveredReceiverRegistry`. The receiver installs the handler filter and the Receiver-Scoped Inbox Key on each receive attempt.
- **Inbox key accessor** (`Chatter.MessageBrokers`, new public). Reads the key the Inbox records a delivery under: the Receiver-Scoped Inbox Key for a Bound Receiver's delivery, the bare `MessageId` otherwise. The in-memory, relational and forwarding inboxes read it.
- **Inbox key length facet** (`Chatter.MessageBrokers`, new public). An inbox may report the maximum key length of each store it writes to. `BrokeredMessageInbox<TContext>` reports its context's. The forwarding inbox reports each registered context's.
- **Binding startup check** (`Chatter.MessageBrokers`, new internal). Registered by the binding overloads. It refuses the binding mistakes and a receiving path too long for an inbox key column.
- **Azure Service Bus binding overloads** (`Chatter.MessageBrokers.AzureServiceBus`, new public). `AddTopicSubscription<TEvent>` and `AddSessionTopicSubscription<TEvent>` overloads that take a binding.
- **Cosmos Bound Receiver refusal** (`Chatter.MessageBrokers.Reliability.Cosmos`, new internal). Registered by `WithCosmosInbox` and `WithCosmosDocumentReliability<TCommand>`. It refuses a host that has a Bound Receiver.
- **README correction** (`src/Chatter.MessageBrokers/src/README.md`). States that several receivers may run per message type, each its own hosted service.

## State and ownership

| State | Lives in | Owner and writer |
|---|---|---|
| Relational Reliability Registry | Singleton instance captured into its descriptor at registration | The multi-context entry, at registration only. Read-only afterwards. |
| Host service collection reference | Inside the registry's registration record | The multi-context entry stores it. The multi-context startup check reads it once. |
| Open Unit of Work record | Flow-local value in an `AsyncLocal` on a scoped instance, one value per call flow | The selected per-context Unit of Work and `IUnitOfWork<TContext>`. Each sets the record on entry to `ExecuteAsync`, in the async method that awaits its operation, to the earlier stack with its context on top, and restores the earlier value in `finally`. No other flow reads it. |
| Delivery Entry, per context | The delivery's `MessageBrokerContext.Container` | `BeginReceiveAttempt` installs it empty. `InboxBehavior` fills one slot per context key. |
| Handler filter | The delivery's `MessageBrokerContext.Container` | `BeginReceiveAttempt` installs it for a Bound Receiver. `EventDispatcher` spends it. |
| Receiver-Scoped Inbox Key | The delivery's `MessageBrokerContext.Container` | The Bound Receiver, once per delivery, from its started `MessageReceiverPath` and the delivery's `MessageId`. |
| Bound-handler set | `ReceiverOptions`, retained in the `DiscoveredReceiverRegistry` | The binding overloads, at registration. |
| Inbox markers | Each context's own `InboxMessage` table | `BrokeredMessageInbox<TContext>` of that context, inside its Unit of Work. |
| Outbox rows | Each context's own `OutboxMessage` table | `BrokeredMessageOutbox<TContext>` of the open Unit of Work's context. That context's drain stamps them. |
| `IPersistanceTransaction` and `"CurrentTransactionId"` | The delivery's `TransactionContext.Container` | The Unit of Work executing at that moment, as today. |
| Retention options | One per context in multi-context mode, the single `EntityFrameworkReliabilityOptions` singleton otherwise | The registration entry that configured them. |

## Contracts and seams

- **Selection facet.** `IReliabilityContextSelector.Select(Type commandType)` returns a `ReliabilityContextSelection` carrying a context key, an exempt flag, and for a mapped command the context's `IUnitOfWork`, `IBrokeredMessageInbox` and `IOutboxProcessor`. It throws `InvalidOperationException` for a command neither mapped nor exempted, naming it. It reports the open context from the record of the calling flow, and throws for a Cross-Context Dispatch, naming the command, its context and the open one (ADR-0045). It never returns another context's ports. Core behaviours use it only when their injected port implements it.
- **Delivery Entry.** `Admits(contextKey, message)` admits the first message per key in an attempt and only that one. A key with no admitted message admits the next one it sees. Single-context hosts and the in-memory tier use one fixed key, so `Admits` reads exactly as today.
- **Multi-context registration entry.** `WithRelationalReliability(r => r.ForContext<TContext>(c => c.HandledCommandsIn(assembly).Command<TCommand>().Exempt<TCommand>().WithRetention(options)))`. `HandledCommandsIn` maps every `ICommand` that has a handler type in that assembly, found by scanning the assembly at registration. Refusals at registration: a command mapped to two contexts (naming it and both contexts), a command both mapped and exempted, a context named in two `ForContext` groups, a span outside its usable range (the existing `RefuseSpanOutsideUsableRange` rule), and a mix with any single-context entry point in either order. Every refusal leaves the collection unchanged.
- **Forwarding ports.** Forward to the context on top of the open Unit of Work record of the calling flow. With that record empty, they forward to the only registered context, or refuse with `InvalidOperationException` naming every registered context.
- **Context-Typed Unit of Work.** `IUnitOfWork<TContext> : IUnitOfWork`. `ExecuteAsync` opens or adopts the Unit of Work on `TContext` and sets the record of its flow with `TContext` on top for its duration. It refuses with `InvalidOperationException` when a Unit of Work on another context is already open in its own call flow, including a flow started inside that Unit of Work. A Unit of Work open in another flow of the same scope does not count.
- **Outbox drain target.** A target names a drain and how to resolve its store from a poll's scope. The core drain casts that store to `IPollableOutboxStore` and builds the target's `OutboxProcessor` over it. The Drain Claim and the processed stamp therefore run in that store's own context's transaction (ADR-0035). A failing poll on one target is logged and retried on that target's next poll and does not stop the others.
- **Handler filter.** Applies to the first Event dispatch of its Event type on the context that carries it, in the receive attempt that installed it, and only that dispatch. It keeps the resolved handlers whose implementation type is in the bound set, in resolution order. When none remain, the dispatch throws `InvalidOperationException` naming the receiver and the bound types. `EventDispatcher` reads the filter from `IMessageHandlerContext.Container` and keeps its constructor.
- **Binding.** `ReceiverOptions` gains a bound-handler set. Empty or absent means unbound. It is set through new `AddReceiver<TMessage>` overloads and the Azure Service Bus overloads (`bind => bind.To<THandler>()`, `THandler : IMessageHandler<TEvent>`). Existing signatures are unchanged. `[BrokeredMessage]` receivers stay unbound.
- **Inbox key.** `GetInboxKey()` on `IMessageBrokerContext` returns `<receiving path>|<MessageId>` for a Bound Receiver's delivery and `MessageId` otherwise. The receiving path is the receiver's started `MessageReceiverPath`, for example `<topic>/Subscriptions/<sub>` on Azure Service Bus (ADR-0044).
- **Inbox key length facet.** Reports, per store, a name and a maximum length or none. `BrokeredMessageInbox<TContext>` reads the length from the relational type mapping of `InboxMessage.MessageId` in `TContext`'s model, which is 450 for an unconfigured SQL Server key and none for SQLite.
- **Startup checks.** Each runs in `IHostedLifecycleService.StartingAsync`, which the host completes for every hosted service before any `StartAsync` runs, so no receiver or drain starts after a refusal. Each refusal is an `InvalidOperationException` that names what it refuses.

## Trust boundaries

- **Inbound deliveries.** The body, headers and `MessageId` of a brokered message are untrusted. The body is read only by the body converter. Headers follow Inbound Header Trust and choose no context, binding or key. `MessageId` is used as data inside the inbox key: its length is checked against the column at receive, and it is never parsed. A sender who controls `MessageId` can already suppress a delivery today by reusing another message's id at the same receiver. Crafting an id that equals another receiver's Receiver-Scoped Inbox Key in a shared inbox store gives the same power and no new authority.
- **Host configuration.** The registry, exemptions, bindings, receiving paths and retention spans come from host code and configuration, which hold full authority. The startup checks read them as data and refuse the inconsistent ones.
- **Database connections.** The shared-table check reads `DbConnection.DataSource` and `DbConnection.Database` without opening the connection. Refusal messages name the data source and database only. They never include a connection string, which can hold a credential.
- **Handlers.** A handler reaches only the ports of its running command's context. Writing to another module's database requires `IUnitOfWork<TContext>`, which is refused while another context's Unit of Work is open in the handler's call flow. A concurrent dispatch in the same scope never changes which context a handler's ports reach.
- **Broker.** Delivery counts, dead-lettering and settlement remain the broker's. Binding changes which handlers run, not how a delivery is settled.

## Lifecycle

- **Host.** Registration (staged entry points commit) → provider build → `StartingAsync` startup checks → receivers, drains and Retention Purges start → stop. A refusal at any check stops the host before the first receive.
- **Registry.** Staged → committed at registration → validated at startup → read-only while the host runs.
- **Command in multi-context mode.** Selected → exempt: `next()` with no Unit of Work of its own; or mapped: Unit of Work opened or adopted, the flow's record set with that context on top → Delivery Entry checked for that context → inbox claim, handler, stamp → single save and commit → the flow's record restored → that context's outbox batch processed.
- **Receive attempt.** Started (`BeginReceiveAttempt` installs an empty per-context Delivery Entry, and for a Bound Receiver the handler filter) → dispatched → Delivery Entries filled per context, filter spent → settled, or retried with both installed afresh.
- **Inbox marker.** Absent → claimed (no `ReceivedByInboxAtUtc`) → stamped → expired or purged, unchanged (ADR-0033, ADR-0026). It is keyed by the bare `MessageId` or the Receiver-Scoped Inbox Key.
- **Outbox row.** Staged in the open Unit of Work's context → committed → claimed by that context's drain → published and stamped, or deferred → purged after retention.

## Existing-path coverage

- **Single-context hosts.** Same entry points, same registrations, no registry, no facet on their ports, one Delivery Entry key, one drain loop, one Retention Purge. Their existing tests stay unchanged.
- **Concurrent dispatch in a single-context host.** No open Unit of Work record exists, so concurrent dispatch there is unchanged.
- **Unbound receivers.** No filter and no key change. `GetInboxKey()` returns the bare `MessageId`. No binding startup check is registered unless some receiver is bound.
- **In-memory inbox and outbox.** Unchanged for unbound receivers. A Bound Receiver's deliveries use the Receiver-Scoped Inbox Key in the in-memory inbox too. It has no length limit.
- **Attribute-discovered receivers.** Unchanged and unbound.
- **`EventDispatcher`.** Unchanged when the context carries no filter, which covers every in-process publish and every unbound delivery.
- **Receivers that override `DispatchReceivedMessageAsync`, such as `ChangeFeedReceiver`.** The Delivery Entry rule is unchanged. A filter applies by Event type, not by payload instance, so a receiver that builds a fresh Event still has its first dispatch filtered.
- **Outbox drain.** With no drain target registered it is today's loop. In multi-context mode the entry registers one target per context.
- **RabbitMQ and SQL Service Broker.** They get binding through the core receiver options only, with no package change.
- **Cosmos tier.** Unchanged except for the refusal in D6. Its startup check passes for a host with no Bound Receiver.
- **Message Brokers README.** Lines 32 and 191 are corrected on purpose to state that several receivers may run per message type.

## Failure modes

- **Command mapped twice, mapped and exempted, context grouped twice, or a mix of entry modes.** Detected at registration. Throws naming what collides, and the service collection is unchanged.
- **Handled command neither mapped nor exempted.** Detected at startup from the host's handler descriptors. Throws naming the command. If such a command is ever dispatched in a host without the startup check, for example one built without the Generic Host, `Select` throws at handle time.
- **Two contexts on one inbox table.** Detected at startup. Throws naming both contexts, the table, the data source and the database. The same database under two spellings is not detected (D3).
- **Context model maps no `InboxMessage`.** No table to compare and no limit to report. The first receive on that context fails as today, through Recovery.
- **Cross-Context Dispatch.** Detected by `Select`. Throws, and the caller's Unit of Work rolls back.
- **Port used with no open Unit of Work while several contexts are registered.** Throws naming the contexts. A send through `IRouteBrokeredMessages` is refused the same way. This covers a flow that does not descend from a Unit of Work, even while another flow in the same scope has one open.
- **Two dispatches on the same context concurrent in one scope.** Unsupported, as today, because the scope's `DbContext` is not thread-safe. Not detected.
- **A handler context shared by concurrent dispatches.** Out of contract, because the context container is unsynchronized (ADR-0011). Not detected.
- **One context's commit fails after another context committed in the same delivery.** Each context's work is one local transaction. The delivery fails through Recovery. On retry, the committed context's inbox skips its Command, and the failed one runs again.
- **Binding mistakes.** Detected at startup. Throws naming the receiver and the handler.
- **Filter matches no resolved handler.** The dispatch throws, and the delivery fails through Recovery to the Error Queue. It is never acknowledged having run nothing.
- **Receiving path too long.** Detected at startup when path length + 1 + 128 exceeds a reported column length. Throws naming the receiver, its path, the store and the limit.
- **Derived key longer than the column at receive.** For example a non-Azure broker's long `MessageId`. The relational inbox throws before claiming. The delivery fails through Recovery and is never truncated or hashed.
- **Bound Receiver with a Cosmos inbox.** Detected at startup. Throws naming the receiver and the Cosmos registration.
- **A drain or purge pass fails for one context.** Logged at Error. That context retries on its next pass, and other contexts are unaffected.

## Decisions

### D1: Context selection from a closed registry

Taken, strong recommendation, listed for veto. Each reliability behaviour selects, at handle time, the one context the Relational Reliability Registry maps the command to. It does this through a selection facet that `Chatter.MessageBrokers` publishes and that the multi-context ports implement, so the core behaviours keep their constructors and add no `InternalsVisibleTo` grant. The registry is closed: a handled command that is neither mapped nor exempted is refused at startup. A command mapped to two contexts, or both mapped and exempted, is refused at registration. The multi-context entry is mutually exclusive with the single-context entry points, and a refusal changes nothing in the service collection. Touches: none of scope, an ADR amendment, a trust boundary, a credential or the merge path. It implements the PRD as written. Recorded in ADR-0046.

### D2: Ports forward to the open Unit of Work

Taken, strong recommendation, listed for veto. The non-generic `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` forward to the Unit of Work open for the running command. When none is open and more than one context is registered, each refuses and names the registered contexts. `IUnitOfWork<TContext>` is the Context-Typed Unit of Work for code outside handlers, registered in multi-context mode only. It refuses to open while another context's Unit of Work is open in its own call flow. The open Unit of Work is recorded per call flow, not per DI scope, so concurrent dispatches in one scope never read each other's record. Touches: a trust boundary, because a handler reaches only its running command's database. Recorded in ADR-0047.

### D3: Delivery Entry per receive attempt and per context

Taken, strong recommendation, listed for veto. The Delivery Entry is kept per receive attempt and per context. Each registered context's inbox must be its own table. Startup refuses two registered contexts whose models map `InboxMessage` to the same schema-qualified table on the same data source and database, as their connections report them. Residual: one database reached under two different spellings is not detected. Touches: scope, by adding a startup refusal the PRD does not list, and a credential boundary, because the refusal names the data source and database and never the connection string. Recorded in ADR-0048, which refines ADR-0041 and leaves it unchanged.

### D4: Event-only binding that filters resolved handlers

Taken, strong recommendation, listed for veto. Binding is event-only and lives in the core `ReceiverOptions`. A Bound Receiver filters the event dispatcher's resolved handlers for the delivered Event only: the first dispatch of its Event type in each receive attempt. An in-process publish still reaches every handler. Keyed services are rejected. Startup refuses a handler bound twice, a handler unbound while every receiver of its type is bound, and a binding on a Command receiver. It also refuses a bound type that is not a registered handler of the receiver's Event. A filter that matches no handler fails the delivery. The inbox reads the Receiver-Scoped Inbox Key from the delivery's context through `GetInboxKey()`. Touches: scope, by adding the fourth refusal and the no-match failure. Recorded in ADR-0049.

### D5: Cross-Context Dispatch refused

Taken, strong recommendation, listed for veto. An in-process dispatch, inside one context's open Unit of Work, of a Command mapped to another context is refused by `Select`. A Command mapped to the same context adopts the caller's transaction (ADR-0034). Touches: none. Recorded in ADR-0045, which stays unchanged.

### D6: Bound Receivers refused alongside a Cosmos inbox

Taken, strong recommendation, listed for veto. Two Bound Receivers of one Event can reach one Cosmos container, or the standalone Cosmos inbox, and would collide on the marker id. A host that configures a Bound Receiver alongside a Cosmos inbox, standalone (`WithCosmosInbox`) or document-tier (`WithCosmosDocumentReliability<TCommand>`), is therefore refused at startup, naming both. The Cosmos tier does not derive the key in this initiative. Touches: scope (it answers the PRD's open note), an ADR amendment to ADR-0044, which is proposed, and `Chatter.MessageBrokers.Reliability.Cosmos`, which gains a startup check. Recorded by amending ADR-0044.

### D7: Length rule for the Receiver-Scoped Inbox Key

Taken, strong recommendation, listed for veto. The Receiver-Scoped Inbox Key must fit each registered context's inbox key column. The column length is read at startup from the EF model's relational mapping of `InboxMessage.MessageId`, which is 450 characters on SQL Server for an unconfigured string key. A Bound Receiver is refused at startup when its receiving path length plus 1 plus 128 (the Azure Service Bus `MessageId` maximum) exceeds that length. For example, an Azure Service Bus path `<topic>/Subscriptions/<sub>` must be at most 321 characters against a 450-character column. A column that reports no length sets no limit. At receive, a derived key longer than the column fails the delivery through Recovery and is never truncated or hashed. Touches: scope (it answers the PRD's length note). No ADR: fails hard to reverse.

### D8: Per-context drains and Retention Purges

Taken, strong recommendation, listed for veto. Each registered context gets its own outbox drain, a core drain target looped independently, and its own Retention Purge, a `ReliabilityRetentionPurgeService<TContext>` with that context's options. Each drain claims rows inside its own context's transaction (ADR-0035). Touches: none. No ADR: fails surprising without context.

### D9: Startup checks run before any receiver or drain starts

Taken, strong recommendation, listed for veto. Every "refused at startup" check runs in `IHostedLifecycleService.StartingAsync`. Each check is registered only by the feature that needs it: the multi-context entry, the binding overloads, and the Cosmos inbox doors. A handle-time refusal backs up the closed-registry check. The closed-registry check reads the host's handler descriptors from the service collection the multi-context entry captured. The binding check resolves the Event's handlers in a validation scope it disposes. Touches: none. No ADR: fails hard to reverse.

## Verification strategy

Validation is `dotnet test` on `Chatter.sln` (`CLAUDE.md`). Suites: `Chatter.MessageBrokers.Reliability.EntityFramework.Tests` (unit, SQLite, SQL Server), `Chatter.MessageBrokers.Tests`, `Chatter.CQRS.Tests`, `Chatter.MessageBrokers.AzureServiceBus.Tests` (unit and Azure Service Bus emulator) and `Chatter.MessageBrokers.Reliability.Cosmos.Tests`.

| Acceptance criterion | Proof |
|---|---|
| A's command commits writes, marker and outbox rows in A's database only, same for B | SQL Server, two databases in one container. SQLite behaviour test over two database files. |
| Redelivered B command deduplicated by B, never looked up in A | SQL Server, two databases. SQLite with a recording inbox on A. |
| A's and B's rows dispatched once, drain claim per context | SQL Server: two drains per context race one row under `READ_COMMITTED_SNAPSHOT` ON and OFF, as in `WhenArbitratingOutboxDrainsOnSqlServer`. Unit: one loop per drain target. |
| Command mapped to two contexts refused at registration, naming it and both | EF unit. |
| Unmapped, unexempted command refused at startup. Mapped and exempted refused at registration | EF unit: a built host's `StartAsync` throws before any receiver starts. Registration unit. |
| Single and multi-context registration together refused, collection unchanged | EF unit, extending the `WhenBindingReliabilityContext` staging sweep to the new entry in both orders. |
| Exempted command runs with no Unit of Work, sends staged in an open one's outbox | SQLite behaviour test. |
| Injected ports reach the running context, refuse with none open | SQLite behaviour test and EF unit. |
| `IUnitOfWork<A>` outside a handler commits writes and sends in A | SQLite and SQL Server. |
| Send outside any Unit of Work with several contexts refused | EF unit. |
| B's command dispatched in A's Unit of Work refused, A's adopts | SQLite behaviour test. |
| Dispatches to A and to B running concurrently in one DI scope each commit writes, marker and outbox rows in their own context only. A B dispatch started from a child flow inside A's Unit of Work is refused | SQLite behaviour test over two database files with `Task.WhenAll`. EF unit: a record set in one flow is not visible to a sibling flow. |
| Event dispatching to A and B gated in each inbox across a recovery retry | `Chatter.MessageBrokers.Tests` receiver-level test with two keyed contexts, and SQLite end to end. |
| Retention per context | SQLite purge test per context. |
| Two bound subscriptions, each runs only its own handler once | Azure Service Bus emulator (new topic and two subscriptions in `Integration/Config.json`). `Chatter.CQRS.Tests` dispatcher unit. |
| A throwing handler on one subscription does not skip or re-run the other, counts and dead-lettering per subscription | Azure Service Bus emulator: delivery count and dead-letter queue read per subscription. |
| Two bound subscriptions, one shared store, one message id: each command once, neither skipped. Same for in-memory | Azure Service Bus emulator over a SQL Server inbox. `Chatter.MessageBrokers.Tests` in-memory inbox unit. |
| Receiving path too long refused at startup | EF unit over a SQL Server model built without a connection (mapping size 450). SQLite model reports no limit. |
| Handler bound twice, unbound handler while every receiver is bound, binding on a Command receiver refused | `Chatter.MessageBrokers.Tests` unit. |
| In-process publish of a bound Event reaches every handler | `Chatter.CQRS.Tests` and `Chatter.MessageBrokers.Tests` unit. |
| Unbound receiver and single-context host unchanged, existing tests pass unchanged | Full `dotnet test`. A diff check confirms that the #556 and #557 slices edit no existing single-context or unbound-receiver test. |
| README describes several receivers per message type | Review against `AddReceiverImpl`, and an existing or new unit fact that two `AddReceiver<T>` calls register two hosted services. |

The Cosmos refusal is proved by a `Chatter.MessageBrokers.Reliability.Cosmos.Tests` unit test for each Cosmos door.

**Optional capabilities.** Docker is detected by `DockerEnvironment.IsAvailable` through `[RequiresDockerFact]` and `[RequiresDockerTheory]`. Without Docker, the SQL Server and emulator facts are skipped with the skip reason, never failed, and the unit and SQLite facts above still run. The lock-wait proof of the per-context drain claim then stays unproved locally and runs in CI, where Docker is available. `[RequiresRealServiceBusNamespaceFact]` is not needed.

## Seam order

1. **#556 core seams** (`Chatter.MessageBrokers`): selection facet and its use in the three behaviours, per-context Delivery Entry, outbox drain targets. Depends on nothing.
2. **#556 relational multi-context** (`Chatter.MessageBrokers.Reliability.EntityFramework`): registry, `WithRelationalReliability`, forwarding ports, open Unit of Work record, `IUnitOfWork<TContext>`, per-context drains and Retention Purges, the multi-context startup check and the shared-table refusal. Depends on 1.
3. **#557 handler filter** (`Chatter.CQRS`): filter type and `EventDispatcher` change. Depends on nothing, and lands after 2 by the PRD's ordering.
4. **#557 core binding** (`Chatter.MessageBrokers`): `ReceiverOptions` binding, `AddReceiver` overloads, message type in the discovered registry, filter and key installed per attempt, `GetInboxKey()`, in-memory inbox key, key length facet, binding startup check. Depends on 3.
5. **#557 relational key** (`Chatter.MessageBrokers.Reliability.EntityFramework`): the relational and forwarding inboxes read `GetInboxKey()`, report their key lengths, and fail a key too long at receive. Depends on 2 and 4.
6. **#557 Azure Service Bus** (`Chatter.MessageBrokers.AzureServiceBus`): binding overloads and the emulator test. Depends on 4 and 5.
7. **#557 Cosmos refusal** (`Chatter.MessageBrokers.Reliability.Cosmos`). Depends on 4.
8. **README correction** (`src/Chatter.MessageBrokers/src/README.md`). Independent of all the above. Each other slice updates its own module README and CHANGELOG.

**Versioning.** Minor bumps are confirmed for `Chatter.MessageBrokers.Reliability.EntityFramework`, `Chatter.MessageBrokers`, `Chatter.MessageBrokers.AzureServiceBus` and `Chatter.CQRS`, each of which gains public, backward-compatible capability. The Cosmos refusal adds a bump for `Chatter.MessageBrokers.Reliability.Cosmos`, expected to be a patch because it adds a startup refusal and no public API. The bump-type engine decides at delivery. `Chatter.MessageBrokers.RabbitMQ`, `Chatter.MessageBrokers.SqlServiceBroker`, `Chatter.SqlChangeFeed` and `Chatter.MessageBrokers.AzureServiceBus.Auth` change no code and need no bump.

## Open questions

None

## Amendments

None yet.
