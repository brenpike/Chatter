---
status: proposed
date: 2026-12-09
---

# Each command runs on the one context the relational reliability registry maps it to

A modular monolith runs several modules in one host, each with its own `DbContext` and database. The relational reliability pipeline binds one `DbContext` per pipeline (`ReliabilityContextBinding`, `BindReliabilityContext` in `Extensions.cs`; ADR-0006, "Clarifying amendment — the one-`DbContext` rule governs single-context mode", narrows that rule to the single-context entry points), and the command pipeline cannot register a behaviour conditionally (ADR-0008). Each reliability behaviour (`UnitOfWorkBehavior`, `InboxBehavior`, `OutboxProcessingBehavior`) therefore calls `Select` with the command type at handle time, before `next()`, and uses the port `Select` returns: the Unit of Work, Brokered Message Inbox or outbox processor of the context the Relational Reliability Registry maps that type to. Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

The registry is closed. The registry maps a command type to one context or records it as a Reliability Exemption. The multi-context startup check reads the closed, non-keyed `IMessageHandler<T>` descriptors and refuses each command type among them that the registry neither maps nor exempts, naming it; `Select` refuses any other unmapped command type at handle time. The multi-context entry refuses at registration a command type mapped to two contexts, or both mapped and exempted, naming the command type and the contexts involved. The multi-context registration entry is mutually exclusive with the single-context entry points (`WithUnitOfWorkBehavior<TContext>`, `WithInboxBehavior<TContext>`, `WithOutboxProcessingBehavior<TContext>`, `WithReliabilityRetention<TContext>`). The multi-context entry is called once per host: a second call on one service collection is refused, naming the entry. It stages its mutations like the single-context entry points do (ADR-0032), so a refusal changes nothing in the service collection.

The core behaviours keep their constructors. Each one checks whether the port it was given also implements a selection facet that `Chatter.MessageBrokers` publishes. When it does, the behaviour calls that facet's `Select` with the command type before `next()` and uses the port it returns. When it does not, the behaviour runs as it does today. This follows the Reliability-Store Facet Resolution precedent, where a secondary facet is obtained by casting the resolved primary at the consumption site. `Select` also raises the Cross-Context Dispatch refusal (ADR-0045): it throws `InvalidOperationException` for a command type the registry maps to one context when the calling flow descends from another context's open Unit of Work.

## Considered options

- **Selection inside the behaviours from a closed registry (chosen).** One pipeline serves every module, as ADR-0008 requires. Each behaviour uses the port `Select` returns for the command type, and the startup check refuses a handled command type the registry neither maps nor exempts before any receiver starts.
- **Closed-generic behaviour registrations per mapped command.** Rejected: the open-generic behaviours still run for every command, closed-generic registrations fall outside the package-guaranteed behaviour order, and a command missing from the scan would run with no reliability without an error.
- **The command names its context (marker interface or attribute).** Rejected: a second source of truth next to the registration, and a domain type carrying infrastructure. ADR-0008 rejected the same shape for the document tier.
- **An open registry with a default context for unmapped commands.** Rejected: a forgotten mapping would open the command's Unit of Work, inbox and outbox on the default context without an error.
- **Reliability behaviours owned by the EntityFramework package, or a new `InternalsVisibleTo` grant to reach core internals.** Rejected: the core `AssemblyInfo.cs` records production grants as debt and asks for a published capability instead, and duplicated behaviours would drift from the core Delivery Entry rule.

## Consequences

- In multi-context mode the startup check, which runs at Generic Host startup, reads the closed, non-keyed `IMessageHandler<T>` descriptors and refuses each command type among them that the registry neither maps nor exempts, naming it, so the host stops before any receiver starts. `Select` refuses any other unmapped command type at handle time.
- A single-context host has no registry. Its ports implement no selection facet, so its behaviours run exactly as before.
- ADR-0006's one-`DbContext`-per-pipeline rule governs single-context mode only, as its "Clarifying amendment — the one-`DbContext` rule governs single-context mode" records. In multi-context mode one pipeline carries several contexts, and each behaviour uses the port `Select` returns for the command type: that of the context the registry maps that type to.
- The registry's key names what is mapped. In this initiative that is a command type only, and a receiver key can be added for #539 without changing lookups by command.
- `Chatter.MessageBrokers` gains a public selection facet and `Chatter.MessageBrokers.Reliability.EntityFramework` a public multi-context registration entry. Both are additive.
- The registry, the selection facet and the startup checks are described in the initiative's solution design, `docs/initiatives/multi-context-reliability/solution-design.md`.
