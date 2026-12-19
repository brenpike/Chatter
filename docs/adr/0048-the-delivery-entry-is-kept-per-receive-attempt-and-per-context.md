---
status: proposed
date: 2026-12-09
---

# The Delivery Entry is kept per receive attempt and per context

ADR-0041 gates one message per receive attempt: the Delivery Entry, the first message the Inbox sees on the delivery's context in that attempt. A fresh Delivery Entry is installed before each attempt dispatches anything. In multi-context mode one delivered Event can have handlers that dispatch one Command the registry maps to context A and one it maps to context B. With a single entry per attempt, the entry admits only the first of them, and the other passes through with no inbox call. Initiative `multi-context-reliability`, issue #556. What happens after a failure is decided by initiative `multi-context-failure-outcomes`, issue #569.

The Delivery Entry is therefore kept per receive attempt and per context. The first command of a context in an attempt holds that context's inbox slot, per ADR-0041, and that same command is admitted again when it is presented again. The exact rule is in the solution design's [Delivery Entry contract](../initiatives/multi-context-reliability/solution-design.md#delivery-entry-contract) section. What that context's inbox store then does, such as with a blank `MessageId` or one it has already stamped, is the store's own rule.

Each context keeps its inbox in its own table and its outbox in its own table, and Generic Host startup refuses a host that maps two contexts' inboxes, or two contexts' outboxes, onto one table. Each context's inbox keys its record by the bare `MessageId`, so in a shared table one context's inbox would read the record another context's inbox wrote under the same key and apply its own duplicate rule to it, without an error. On a shared outbox table one context's drain would claim rows another context's outbox added. How startup decides that two contexts share a table, and what a refusal names, is set out in the solution design's [Startup checks](../initiatives/multi-context-reliability/solution-design.md#startup-checks) section; the Delivery Entry's interface is in its [Delivery Entry contract](../initiatives/multi-context-reliability/solution-design.md#delivery-entry-contract) section.

This ADR refines ADR-0041's admission rule per context and leaves ADR-0041 unchanged, and a single-context host's Delivery Entry is exactly ADR-0041's.

## Considered options

- **One Delivery Entry per receive attempt and per context (chosen).** Another instance dispatched in-process in a context whose slot is already held is not admitted and passes through without an inbox call, as ADR-0041 requires.
- **One Delivery Entry per receive attempt, as today.** Rejected: the second context's inbox would never receive the message, against user story 9.
- **Gate every Command.** Rejected for the reasons ADR-0041 records.
- **Prefix the inbox key with the context, so contexts may share a table.** Rejected: it changes the inbox key form of every multi-context Command, where separate tables already separate the contexts.
- **Compare the model-declared schema and table name as strings, with a rule per provider.** Rejected: a provider that ignores or rewrites a schema, as SQLite ignores every configured schema, would pass two contexts that share one table.

## Consequences

- A host that maps two contexts onto one inbox table, or onto one outbox table, for example two contexts on one database with the default table name, is refused at Generic Host startup and must give one of them its own table. That includes two contexts whose table names differ only in letter case, and two contexts whose provider ignores the schemas they configure.
- Two spellings of one database, such as a host alias and an IP address, are not detected, so a host that uses them shares one table without being told.
- Under an accent-insensitive collation, two table names that differ only by accent can resolve to one table while startup compares them as different, so such a pair is allowed without being told.
- A host whose contexts rely on different login default schemas tells them apart by giving each table an explicit schema.
- When the inboxes of several contexts receive one delivery, each of those inboxes is given the same sender-controlled `MessageId`, so a reused id reaches each of them; separate tables do not limit that. The trust this places on the sender is described in the solution design's [Trust boundaries](../initiatives/multi-context-reliability/solution-design.md#trust-boundaries) section.
