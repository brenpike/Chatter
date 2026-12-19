---
status: proposed
date: 2026-12-09
---

# The non-generic reliability ports forward to the Unit of Work open for the running command

Handlers inject `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` without naming a `DbContext`. In multi-context mode each command runs on the one context the relational reliability registry maps it to (ADR-0046), so these five ports need a rule for which context's store they reach. Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

In multi-context mode these five ports forward to the Unit of Work running for the command: the Unit of Work the reliability pipeline opened for the command's mapped context (ADR-0046), or one a Context-Typed Unit of Work opened. When no Unit of Work is running for them, the forwarding `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` refuse with `InvalidOperationException` naming the registered contexts, whatever the number of registered contexts. `IUnitOfWork` keeps the one-context shortcut: when no Unit of Work is running for it, it forwards to the only registered context, and with more than one registered it refuses the same way. The forwarding ports enforce no limit on the `DbContext` a handler injects or writes to. `IUnitOfWork<TContext>`, the Context-Typed Unit of Work, opens a Unit of Work on `TContext` for code outside any handler, such as an endpoint or a background job.

How a forwarding port finds the Unit of Work running for it, and which Unit of Work counts, is set out in the solution design's [Open contexts](../initiatives/multi-context-reliability/solution-design.md#open-context-stack), [Forwarding ports](../initiatives/multi-context-reliability/solution-design.md#forwarding-ports) and [Context-Typed Unit of Work contract](../initiatives/multi-context-reliability/solution-design.md#context-typed-unit-of-work-contract) sections.

## Considered options

- **Forward to the Unit of Work running for the command, refuse when there is none (chosen).** Handlers keep their constructors, and no port defaults to a designated context.
- **Withdraw the non-generic ports in multi-context mode and require `IUnitOfWork<TContext>` everywhere.** Rejected: every existing handler would change, against user story 5.
- **Keep the one-registered-context shortcut on the send ports.** Rejected: `SendToOutbox` only stages a row, so a send outside a Unit of Work raises no error and leaves the row unsaved unless other code saves that `DbContext`.
- **Default the non-generic ports to a designated context outside a Unit of Work.** Rejected: a send from the wrong module would be staged in the default module's outbox without an error.
- **Keyed port registrations per context.** Rejected: the handler, not the running command, would choose the context.
- **Track one running Unit of Work per DI scope.** Rejected: concurrent dispatches to two contexts in one DI scope would read each other's context.
- **Track the running Unit of Work in the container the command's dispatch carries.** Rejected: a dispatch given a fresh container would escape the ADR-0045 refusal.
- **Take a lock per DI scope around each Unit of Work.** Rejected: a nested dispatch would wait on its own caller.
- **Track the running Unit of Work on a scoped instance.** Rejected: a dispatcher resolved from a new DI scope would escape the ADR-0045 refusal.

## Consequences

- In multi-context mode the forwarding `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor` refuse when no Unit of Work is running for them, whatever the number of registered contexts. Of the five forwarding ports, only `IUnitOfWork` forwards to the only registered context. Code outside a handler opens a Unit of Work with `IUnitOfWork<TContext>`.
- `IUnitOfWork<TContext>` is registered for each context in multi-context mode only. A single-context host gains no registration.
- `IUnitOfWork<TContext>` refuses to open while a Unit of Work on another context is open in the same call flow, for the reason ADR-0045 refuses a Cross-Context Dispatch.
- A send made through `IUnitOfWork<TContext>` is published only by the outbox drain, which is off by default. A host that sends through `IUnitOfWork<TContext>` enables the drain with `WithOutboxPollingProcessor` or by setting `EnableOutboxPollingProcessor` in configuration.
- For a command the registry exempts, the reliability pipeline opens no Unit of Work.
- Forwarding changes no transaction ownership: a Unit of Work adopts only a transaction its own `TContext` instance already holds, or begins one, and commits, rolls back and disposes only a transaction it began (ADR-0006's "Clarifying amendment — per-invocation commit ownership on the unit of work").
- Two dispatches on different contexts running concurrently in one DI scope are supported. Two on the same context share the scope's `DbContext`, which is not thread-safe, and stay unsupported as today. Sharing one handler context between concurrent dispatches stays out of contract under ADR-0011.
