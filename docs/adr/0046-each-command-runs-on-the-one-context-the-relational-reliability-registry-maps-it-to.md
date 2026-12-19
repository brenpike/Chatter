---
status: proposed
date: 2026-12-09
---

# Each command runs on the one context the relational reliability registry maps it to

A modular monolith runs several modules in one host, each with its own `DbContext` and database. The relational reliability pipeline binds one `DbContext` per pipeline (ADR-0006, whose "Clarifying amendment — the one-`DbContext` rule governs single-context mode" narrows that rule to the single-context entry points), and the reliability behaviours are registered open generic, so they run for every command (ADR-0008). One pipeline therefore has to serve every module's commands.

Each command runs on the one context the Relational Reliability Registry maps its type to. The reliability behaviours choose that context per command type at handle time, through a selection facet `Chatter.MessageBrokers` publishes, and keep their constructors. The registry is closed: it maps each command type to one context or records it as a Reliability Exemption, and a command type it neither maps nor exempts is refused, not run on a default context. A host configures the registry through one multi-context registration entry, called once per host and mutually exclusive with the single-context entry points; a registration it refuses changes nothing in the service collection (ADR-0032). Multi-context mode is checked at host startup. The selection facet, the registration entry and its refusals, and the startup checks are described in the initiative's solution design under [Selection facet](../initiatives/multi-context-reliability/solution-design.md#selection-facet), [Multi-context registration](../initiatives/multi-context-reliability/solution-design.md#multi-context-registration) and [Startup checks](../initiatives/multi-context-reliability/solution-design.md#startup-checks). Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

## Considered options

- **Selection inside the behaviours from a closed registry (chosen).** One pipeline serves every module, as ADR-0008 requires, and a command type with no mapping is refused rather than defaulted.
- **Closed-generic behaviour registrations per mapped command.** Rejected: they would sit outside the package-guaranteed behaviour order, beside the open-generic behaviours that still run for every command.
- **The command names its context (marker interface or attribute).** Rejected: a second source of truth on a domain type, the shape ADR-0008 rejected for the document tier.
- **An open registry with a default context for unmapped commands.** Rejected: a forgotten mapping would run on the default context without an error.
- **Reliability behaviours owned by the EntityFramework package, or a new `InternalsVisibleTo` grant to reach core internals.** Rejected: the core asks for a published capability, not duplicated behaviours or new production grants.

## Consequences

- In multi-context mode a handled command type the registry neither maps nor exempts is refused, at host startup or at handle time, as [Startup checks](../initiatives/multi-context-reliability/solution-design.md#startup-checks) describes.
- A single-context host has no registry. What changes for it, and what does not, is listed in the design's [Existing-path coverage](../initiatives/multi-context-reliability/solution-design.md#existing-path-coverage).
- ADR-0006's one-`DbContext`-per-pipeline rule governs single-context mode only, as its "Clarifying amendment — the one-`DbContext` rule governs single-context mode" records. In multi-context mode one pipeline carries several contexts, and each command uses the context the registry maps its type to.
- The registry's key names what is mapped. In this initiative that is a command type only, and a receiver key can be added for #539 without changing lookups by command.
- `Chatter.MessageBrokers` gains a public selection facet and `Chatter.MessageBrokers.Reliability.EntityFramework` a public multi-context registration entry. Both are additive.
