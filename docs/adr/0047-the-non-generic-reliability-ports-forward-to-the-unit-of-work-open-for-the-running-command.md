---
status: proposed
date: 2026-12-09
---

# The non-generic reliability ports forward to the Unit of Work open for the running command

Handlers inject `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` without naming a `DbContext`. In multi-context mode those four ports forward to the Unit of Work open for the running command: the one the reliability behaviours opened on the context the Relational Reliability Registry maps the command to (ADR-0046), or the one a Context-Typed Unit of Work opened. Existing handlers therefore work unchanged, and a send or publish inside a Unit of Work is staged in that Unit of Work's context's outbox. When no Unit of Work is open and more than one context is registered, each port refuses with `InvalidOperationException` and names the registered contexts. With exactly one context registered, the ports reach that context. Code outside any handler, such as an endpoint or a background job, uses `IUnitOfWork<TContext>`, the Context-Typed Unit of Work, to choose its database. Initiative `modular-monolith-reliability`, issue #556.

The open Unit of Work is recorded per DI scope. A Unit of Work that opens records its context for as long as its `ExecuteAsync` runs. A nested Unit of Work on the same context adopts the caller's transaction as today (ADR-0034). Dispatches inside one DI scope already run one at a time, because the scope's `DbContext` is not thread-safe.

## Considered options

- **Forward to the open Unit of Work, refuse when it is ambiguous (chosen).** Handlers keep their constructors, and the database a write lands in follows the command. Nothing defaults.
- **Withdraw the non-generic ports in multi-context mode and require `IUnitOfWork<TContext>` everywhere.** Rejected: every existing handler would change, which defeats user story 5, and a handler would name its module's context twice, once in the registry and once in its constructor.
- **Default the non-generic ports to a designated context outside a Unit of Work.** Rejected: a send from the wrong module would be staged in the default module's outbox without an error.
- **Keyed port registrations per context.** Rejected: the handler would choose the key, not the running command, and a handler shared across modules could not exist.

## Consequences

- A send or publish outside any Unit of Work while more than one context is registered is refused. Such code uses `IUnitOfWork<TContext>`.
- `IUnitOfWork<TContext>` is registered for each context in multi-context mode only. A single-context host gains no registration.
- `IUnitOfWork<TContext>` refuses to open while a Unit of Work on another context is open in the same scope, for the reason ADR-0045 refuses a Cross-Context Dispatch.
- An exempted command opens no Unit of Work. Inside an open one its sends are staged in that Unit of Work's outbox, because the ports forward to it.
- Two dispatches running concurrently in one DI scope are not supported, as they are not today for a shared `DbContext`.
- The forwarding ports and the open Unit of Work record are described in `docs/initiatives/modular-monolith-reliability/solution-design.md` (D2).
