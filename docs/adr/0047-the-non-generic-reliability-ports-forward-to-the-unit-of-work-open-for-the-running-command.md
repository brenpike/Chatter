---
status: proposed
date: 2026-12-09
---

# The non-generic reliability ports forward to the Unit of Work open for the running command

Handlers inject `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` without naming a `DbContext`. In multi-context mode those four ports forward to the Unit of Work open for the running command: the one the reliability behaviours opened on the context the Relational Reliability Registry maps the command to (ADR-0046), or the one a Context-Typed Unit of Work opened. Existing handlers therefore work unchanged, and a send or publish inside a Unit of Work is staged in that Unit of Work's context's outbox. When no Unit of Work is open and more than one context is registered, each port refuses with `InvalidOperationException` and names the registered contexts. With exactly one context registered, the ports reach that context. Code outside any handler, such as an endpoint or a background job, uses `IUnitOfWork<TContext>`, the Context-Typed Unit of Work, to choose its database. Initiative `modular-monolith-reliability`, issue #556.

The open Unit of Work record belongs to the call flow, not the DI scope. A Unit of Work records its context for the call flow that runs its `ExecuteAsync`, meaning the calls it awaits and the work they start, and restores that flow's earlier record when `ExecuteAsync` ends. The record is set and restored in the same async method that awaits the operation, because a change made by a callee that has already returned does not reach its caller. A nested Unit of Work on the same context adopts the caller's transaction as today (ADR-0034).

A flow never sees another flow's record. Dispatches to different contexts running concurrently in one DI scope therefore each reach only their own context. A flow that does not descend from a Unit of Work, such as one started with execution-context flow suppressed or a loop begun earlier, finds no open one, so the ports refuse and name the registered contexts, or reach the only registered context, and never reach another flow's.

`IUnitOfWork<TContext>` and the context selector refuse when a Unit of Work on another context is open in their own call flow, including a flow a handler starts from inside its Unit of Work. ADR-0045 therefore holds for any in-process dispatch, whichever handler context it passes.

## Considered options

- **Forward to the open Unit of Work, refuse when it is ambiguous (chosen).** Handlers keep their constructors, and the database a write lands in follows the command. Nothing defaults.
- **Withdraw the non-generic ports in multi-context mode and require `IUnitOfWork<TContext>` everywhere.** Rejected: every existing handler would change, which defeats user story 5, and a handler would name its module's context twice, once in the registry and once in its constructor.
- **Default the non-generic ports to a designated context outside a Unit of Work.** Rejected: a send from the wrong module would be staged in the default module's outbox without an error.
- **Keyed port registrations per context.** Rejected: the handler would choose the key, not the running command, and a handler shared across modules could not exist.
- **Share one open Unit of Work record per DI scope.** Rejected: concurrent dispatches to contexts A and B in one scope interleave their pushes and pops, so a port reads the other dispatch's context, and a write, marker or send lands in the other module's database without an error.
- **Keep the record in the `TransactionContext` container.** Rejected: `IOutboxProcessor` takes no `TransactionContext`, and a dispatch that does not pass the caller's handler context gets a fresh container, so it would escape the ADR-0045 refusal.
- **Take a lock per DI scope around each Unit of Work.** Rejected: a nested dispatch would wait on its own caller.

## Consequences

- A send or publish outside any Unit of Work while more than one context is registered is refused. Such code uses `IUnitOfWork<TContext>`.
- `IUnitOfWork<TContext>` is registered for each context in multi-context mode only. A single-context host gains no registration.
- `IUnitOfWork<TContext>` refuses to open while a Unit of Work on another context is open in the same call flow, for the reason ADR-0045 refuses a Cross-Context Dispatch.
- An exempted command opens no Unit of Work. Inside an open one its sends are staged in that Unit of Work's outbox, because the ports forward to it.
- Two dispatches on different contexts running concurrently in one DI scope are supported. Two on the same context share the scope's `DbContext`, which is not thread-safe, and stay unsupported as today. Sharing one handler context between concurrent dispatches stays out of contract under ADR-0011.
- The forwarding ports and the open Unit of Work record are described in `docs/initiatives/modular-monolith-reliability/solution-design.md` (D2).
