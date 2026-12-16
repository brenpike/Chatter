---
status: proposed
date: 2026-12-09
---

# A command never dispatches in-process to a command of another context

In multi-context mode each module owns its own `DbContext` and database, with no distributed transaction. A handler running in one context's Unit of Work that dispatches in process a Command the Relational Reliability Registry maps to another context would commit in a second, separate transaction. Such a Cross-Context Dispatch is refused. Modules exchange that work as a message sent through the outbox: the sender commits it with its own writes, and the receiving module handles it in its own transaction. Within one context, adoption of the caller's transaction is unchanged (ADR-0006's "Clarifying amendment — per-invocation commit ownership on the unit of work"). Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

## Considered options

- **Refuse (chosen).** Each module's writes stay in that module's own transaction, and it is the shape modules need anyway once one moves to its own host.
- **Allow, in a separate transaction.** Rejected: one in-process dispatch would span two transactions that commit separately, with no distributed transaction joining them.
- **Convert the in-process dispatch into an outbox send automatically.** Rejected: a caller expecting the result to exist straight away would be wrong.

## Consequences

- The receiving module's command needs a broker entity and a receiver in the host, and the exchange is eventually consistent.
- Delivering an outbox row in process to the receiving module's handler, skipping the broker, is a separate possible feature, out of scope here.
