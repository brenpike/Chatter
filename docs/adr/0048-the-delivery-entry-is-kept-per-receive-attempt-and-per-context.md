---
status: proposed
date: 2026-12-09
---

# The Delivery Entry is kept per receive attempt and per context

ADR-0041 gates one message per receive attempt: the Delivery Entry, the first message the Inbox sees on the delivery's context in that attempt. `BrokeredMessageReceiver.BeginReceiveAttempt` installs a fresh `InboxDeliveryEntry` before each attempt dispatches anything. In multi-context mode one delivered Event can have handlers that dispatch one Command to module A and one to module B. With a single entry per attempt, B's Command would pass the Inbox ungated and re-run on every recovery retry or redelivery. The Delivery Entry is therefore kept per receive attempt and per context. Each registered context admits its own first message in each attempt, and that message is gated in its own context's inbox. Initiative `multi-context-reliability`, issue #556.

Each context's inbox must be its own table. Both contexts record a delivery under the same key, the bare `MessageId`, so a shared table would let A's marker skip B's Command without an error. Startup refuses two registered contexts whose models map `InboxMessage` to the same schema-qualified table on the same data source and database, as their connections report them. The refusal names both contexts, the table, the data source and the database. It never includes the connection string. When only one context's database or schema is unknown, such as an empty database against a named one, or a null schema against an explicit one on a provider whose default schema depends on the login, the pair is logged at Warning and not refused. Two contexts on one data source that both leave the database unnamed, or both leave the schema unnamed, compare equal and are refused, and the refusal names the override: set `Initial Catalog` or an explicit schema. That override is also how a host whose contexts rely on different login defaults tells them apart. One database reached under two different spellings, such as a host alias and an IP address, is not detected.

This refines ADR-0041 and leaves it unchanged. Its G1 to G4 hold per context, and a single-context host has one context, so its Delivery Entry is exactly the one ADR-0041 describes.

## Considered options

- **One Delivery Entry per receive attempt and per context (chosen).** Each module's first Command in an attempt is gated in its own inbox. A nested in-process dispatch on the same context still passes through, as ADR-0041 requires.
- **One Delivery Entry per receive attempt, as today.** Rejected: the second module's Command is never gated, so a retry re-runs it. User story 9 asks for the opposite.
- **Gate every Command.** Rejected for the reasons ADR-0041 records: a gated handler's own nested dispatch would read its parent's claim and be skipped.
- **Prefix the inbox key with the context, so contexts may share a table.** Rejected: it changes the inbox key form of every multi-context Command, uses up key length, and renaming a context would start a new key space. Separate tables are what separate databases already give.

## Consequences

- A host that maps two contexts onto one inbox table, for example two contexts on one database with the default table name, is refused at startup and must give one of them its own table.
- The residual stands: two spellings of one database are not detected, and a host that does this shares one table without being told. A pair where only one context's database or schema is unknown, an empty database against a named one or a null schema against an explicit one on a provider whose default schema depends on the login, is logged at Warning and not refused, so such a host can share one table after a warning. Contexts that rely on different login defaults are refused when both leave the database or the schema unnamed on one data source; the host sets `Initial Catalog` or an explicit schema to tell them apart.
- Within one context, a later Command in the same attempt stays at-least-once on retry or redelivery, as ADR-0041 G2 states.
- The startup check is described in the initiative's solution design, `docs/initiatives/multi-context-reliability/solution-design.md`.
