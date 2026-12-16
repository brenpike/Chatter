---
status: proposed
date: 2026-12-09
---

# A command never dispatches in-process to a command of another context

In multi-context mode each module has its own `DbContext`, and no distributed transaction joins two contexts. A Cross-Context Dispatch, an in-process dispatch of a Command the Relational Reliability Registry maps to another context, is refused when the dispatching call flow descends from the open Unit of Work of another context, whichever DI scope resolved the dispatcher. Modules exchange such work as a message sent through the outbox. A same-context dispatch is not refused and runs as today. Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

## Considered options

- **Refuse (chosen).** Modules exchange the work as a message sent through the outbox, the shape they need anyway once one moves to its own host.
- **Allow, in a separate transaction.** Rejected: one in-process dispatch would span two transactions that commit separately, with no distributed transaction joining them.
- **Convert the in-process dispatch into an outbox send automatically.** Rejected: a caller expecting the result to exist straight away would be wrong.

## Consequences

- The receiving module's command needs a broker entity and a receiver in the host, and the exchange is eventually consistent.
- Delivering an outbox row in process to the receiving module's handler, skipping the broker, is a separate possible feature, out of scope here.
