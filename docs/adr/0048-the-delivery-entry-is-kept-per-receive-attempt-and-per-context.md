---
status: proposed
date: 2026-12-09
---

# The Delivery Entry is kept per receive attempt and per context

ADR-0041 gates one message per receive attempt: the Delivery Entry, the first message the Inbox sees on the delivery's context in that attempt. `BrokeredMessageReceiver.BeginReceiveAttempt` installs a fresh `InboxDeliveryEntry` before each attempt dispatches anything. In multi-context mode one delivered Event can have handlers that dispatch one Command to module A and one to module B. With a single entry per attempt, B's Command would pass the Inbox ungated and re-run on every recovery retry or redelivery. The Delivery Entry is therefore kept per receive attempt and per context. Each registered context admits its own first message in each attempt, and that message is gated in its own context's inbox. Initiative `modular-monolith-reliability`, issue #556.

Each context's inbox must be its own table. Both contexts record a delivery under the same key, the bare `MessageId` (ADR-0044), so a shared table would let A's marker skip B's Command without an error. Startup refuses two registered contexts whose models map `InboxMessage` to the same schema-qualified table on the same data source and database, as their connections report them. The refusal names both contexts, the table, the data source and the database. It never includes the connection string. One database reached under two different spellings, such as a host alias and an IP address, is not detected.

This refines ADR-0041 and leaves it unchanged. Its G1 to G4 hold per context, and a single-context host has one context, so its Delivery Entry is exactly the one ADR-0041 describes.

## Considered options

- **One Delivery Entry per receive attempt and per context (chosen).** Each module's first Command in an attempt is gated in its own inbox. A nested in-process dispatch on the same context still passes through, as ADR-0041 requires.
- **One Delivery Entry per receive attempt, as today.** Rejected: the second module's Command is never gated, so a retry re-runs it. User story 9 asks for the opposite.
- **Gate every Command.** Rejected for the reasons ADR-0041 records: a gated handler's own nested dispatch would read its parent's claim and be skipped.
- **Prefix the inbox key with the context, so contexts may share a table.** Rejected: it changes the key form of every multi-context Command beyond ADR-0044's one rule, uses up key length, and renaming a context would start a new key space. Separate tables are what separate databases already give.

## Consequences

- A host that maps two contexts onto one inbox table, for example two contexts on one database with the default table name, is refused at startup and must give one of them its own table.
- The residual stands: two spellings of one database are not detected, and a host that does this shares one table without being told.
- Within one context, a later Command in the same attempt stays at-least-once on retry or redelivery, as ADR-0041 G2 states.
- The startup check is described in `docs/initiatives/modular-monolith-reliability/solution-design.md` (D3).
