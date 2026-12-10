---
status: proposed
date: 2026-12-09
---

# The non-generic reliability ports forward to the Unit of Work open for the running command

Handlers inject `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` without naming a `DbContext`. In multi-context mode those four ports forward to the Unit of Work open for the running command: the one the reliability behaviours opened on the context the Relational Reliability Registry maps the command to (ADR-0046), or the one a Context-Typed Unit of Work opened. Existing handlers therefore work unchanged, and a send or publish inside a Unit of Work is staged in that Unit of Work's context's outbox. When no Unit of Work is open and more than one context is registered, each port refuses with `InvalidOperationException` and names the registered contexts. With exactly one context registered, the ports reach that context. Code outside any handler, such as an endpoint or a background job, uses `IUnitOfWork<TContext>`, the Context-Typed Unit of Work, to choose its database. Initiative `modular-monolith-reliability`, issue #556.

The open-context stack is flow-static: it is held in a static `AsyncLocal`, not in a value held on a scoped instance, so it belongs to the call flow and not to a DI scope. Each stack entry is a node that records its context and the DI scope whose Unit of Work opened it. A Unit of Work pushes its node for the call flow that runs its `ExecuteAsync`, meaning the calls it awaits and the work they start. In its `finally`, `ExecuteAsync` marks its node closed and restores the flow's earlier stack. The stack is set and restored in the same async method that awaits the operation, because a change made by a callee that has already returned does not reach its caller. Readers skip closed nodes. A nested Unit of Work on the same context adopts the caller's transaction as today (ADR-0034).

The forwarding ports forward only to the top open node of their own DI scope. An open node of another DI scope counts only for the refusal check below. When their own DI scope has no open node, the ports act as they do outside any Unit of Work.

A flow never sees another flow's stack. Dispatches to different contexts running concurrently in one DI scope therefore each reach only their own context. A flow that does not descend from a Unit of Work, such as one started with execution-context flow suppressed or a loop begun earlier, finds no open one, so the ports refuse and name the registered contexts, or reach the only registered context, and never reach another flow's. Work a handler starts that outlives its Unit of Work, such as a `Task.Run` or fire-and-forget call, carries the stack it started with, but once the Unit of Work ends its node is closed, so that work finds no open Unit of Work either: its ports refuse and name the registered contexts, or reach the only registered context, and never reach a finished Unit of Work.

`IUnitOfWork<TContext>` and the context selector refuse when a Unit of Work on another context is open in their own call flow, whichever DI scope opened it. This includes a flow a handler starts from inside its Unit of Work, and a dispatch through a dispatcher resolved from a new DI scope inside a Unit of Work, because that dispatch still sees the Unit of Work's context. ADR-0045 therefore holds for any in-process dispatch, whichever handler context it passes and whichever DI scope resolved its dispatcher. A dispatch on the same context from a new DI scope is not refused: it opens its own transaction on that scope's `DbContext`, as today.

## Considered options

- **Forward to the open Unit of Work, refuse when it is ambiguous (chosen).** Handlers keep their constructors, and the database a write lands in follows the command. Nothing defaults.
- **Withdraw the non-generic ports in multi-context mode and require `IUnitOfWork<TContext>` everywhere.** Rejected: every existing handler would change, which defeats user story 5, and a handler would name its module's context twice, once in the registry and once in its constructor.
- **Default the non-generic ports to a designated context outside a Unit of Work.** Rejected: a send from the wrong module would be staged in the default module's outbox without an error.
- **Keyed port registrations per context.** Rejected: the handler would choose the key, not the running command, and a handler shared across modules could not exist.
- **Share one open Unit of Work record per DI scope.** Rejected: concurrent dispatches to contexts A and B in one scope interleave their pushes and pops, so a port reads the other dispatch's context, and a write, marker or send lands in the other module's database without an error.
- **Keep the record in the `TransactionContext` container.** Rejected: `IOutboxProcessor` takes no `TransactionContext`, and a dispatch that does not pass the caller's handler context gets a fresh container, so it would escape the ADR-0045 refusal.
- **Take a lock per DI scope around each Unit of Work.** Rejected: a nested dispatch would wait on its own caller.
- **Keep the record in an `AsyncLocal` held on the scoped instance.** Rejected: a dispatcher resolved from a new DI scope gets a new instance with no open record, so a Cross-Context Dispatch through it escapes the ADR-0045 refusal.
- **Restore the earlier stack in the `finally` without closing the node.** Rejected: work a handler starts that outlives its Unit of Work, such as a `Task.Run` or fire-and-forget call, carries the stack it started with, so it keeps a finished context on top and its ports forward to a Unit of Work that has already ended.

## Consequences

- A send or publish outside any Unit of Work while more than one context is registered is refused. Such code uses `IUnitOfWork<TContext>`.
- `IUnitOfWork<TContext>` is registered for each context in multi-context mode only. A single-context host gains no registration.
- `IUnitOfWork<TContext>` refuses to open while a Unit of Work on another context is open in the same call flow, for the reason ADR-0045 refuses a Cross-Context Dispatch.
- An exempted command opens no Unit of Work. Inside an open one its sends are staged in that Unit of Work's outbox, because the ports forward to it.
- A dispatch through a dispatcher resolved from a new DI scope inside a Unit of Work still sees that Unit of Work's context, so a Cross-Context Dispatch through it is refused (ADR-0045). A dispatch on the same context from a new DI scope opens its own transaction on that scope's `DbContext`, as today.
- Work a handler starts that outlives its Unit of Work, such as a `Task.Run` or fire-and-forget call, finds no open Unit of Work once that Unit of Work ends. Its ports refuse and name the registered contexts, or reach the only registered context, and never reach the finished Unit of Work.
- Two dispatches on different contexts running concurrently in one DI scope are supported. Two on the same context share the scope's `DbContext`, which is not thread-safe, and stay unsupported as today. Sharing one handler context between concurrent dispatches stays out of contract under ADR-0011.
- The forwarding ports and the open-context stack are described in `docs/initiatives/modular-monolith-reliability/solution-design.md` (D2).
