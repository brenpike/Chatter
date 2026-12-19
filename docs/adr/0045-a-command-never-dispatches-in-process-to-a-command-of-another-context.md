---
status: proposed
date: 2026-12-09
---

# A command never dispatches in-process to a command of another context

In multi-context mode each module has its own `DbContext`, and no distributed transaction joins two contexts. A Cross-Context Dispatch is an in-process dispatch, from a call flow inside one context's open Unit of Work, of a Command the Relational Reliability Registry maps to another context. Allowing it would let one call flow span two transactions that commit separately.

A Cross-Context Dispatch is refused, whichever DI scope resolved the dispatcher, and modules exchange such work as a message sent through the outbox. An in-process dispatch of a Command the registry maps to the open Unit of Work's own context is not a Cross-Context Dispatch, and this decision does not refuse it. The selection facet raises the refusal; how it finds the open context is described in the initiative's solution design under [Selection facet](../initiatives/multi-context-reliability/solution-design.md#selection-facet). Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

## Considered options

- **Refuse (chosen).** Modules exchange the work as a message sent through the outbox, the shape they need anyway once one moves to its own host.
- **Allow, in a separate transaction.** Rejected: one call flow would span two transactions with no distributed transaction joining them.
- **Convert the in-process dispatch into an outbox send automatically.** Rejected: it would silently turn a dispatch the caller wrote as in-process into an eventually consistent exchange.

## Consequences

- The receiving module's command needs a broker entity and a receiver in the host, and the exchange is eventually consistent.
- Delivering an outbox row in process to the receiving module's handler, skipping the broker, is a separate possible feature, out of scope here.
- The refusal and how it is detected are described in the initiative's solution design, `docs/initiatives/multi-context-reliability/solution-design.md`, under [Selection facet](../initiatives/multi-context-reliability/solution-design.md#selection-facet).
