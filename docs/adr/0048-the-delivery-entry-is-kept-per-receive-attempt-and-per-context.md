---
status: proposed
date: 2026-12-09
---

# The Delivery Entry is kept per receive attempt and per context

ADR-0041 gates one message per receive attempt: the Delivery Entry, the first message the Inbox sees on the delivery's context in that attempt. `BrokeredMessageReceiver.BeginReceiveAttempt` installs a fresh `InboxDeliveryEntry` before each attempt dispatches anything. In multi-context mode one delivered Event can have handlers that dispatch one Command to module A and one to module B. With a single entry per attempt, B's Command would pass the Inbox ungated and re-run on every recovery retry or redelivery. The Delivery Entry is therefore kept per receive attempt and per context. Each registered context admits its own first message in each attempt, and that message is gated in its own context's inbox. Initiative `multi-context-reliability`, issue #556.

Each context's inbox must be its own table. Both contexts record a delivery under the same key, the bare `MessageId`, so a shared table would let A's marker skip B's Command without an error. Startup compares where each pair of registered contexts maps `InboxMessage`, in four parts: data source, database, schema and table name, with the data source and database as their connections report them. Each part is equal, different or indeterminate. A part left unnamed on both sides is equal; a part unknown on one side only is indeterminate. On SQLite a null schema stays comparable. On SQL Server and on every other provider, a null schema against a named one is indeterminate, because the default schema depends on the login. A pair with any part different is allowed and nothing is logged. Any other pair is refused at startup. The refusal names both contexts, the table, the data source and the database, and never the connection string. When an unnamed or unknown part is among the parts, it also names the override: set `Initial Catalog`, or give the table an explicit schema. That override is also how a host whose contexts rely on different login defaults tells them apart. One database reached under two different spellings, such as a host alias and an IP address, is not detected.

This refines ADR-0041 and leaves it unchanged. Its G1 to G4 hold per context, and a single-context host has one context, so its Delivery Entry is exactly the one ADR-0041 describes.

## Considered options

- **One Delivery Entry per receive attempt and per context (chosen).** Each module's first Command in an attempt is gated in its own inbox. A nested in-process dispatch on the same context still passes through, as ADR-0041 requires.
- **One Delivery Entry per receive attempt, as today.** Rejected: the second module's Command is never gated, so a retry re-runs it. User story 9 asks for the opposite.
- **Gate every Command.** Rejected for the reasons ADR-0041 records: a gated handler's own nested dispatch would read its parent's claim and be skipped.
- **Prefix the inbox key with the context, so contexts may share a table.** Rejected: it changes the inbox key form of every multi-context Command, uses up key length, and renaming a context would start a new key space. Separate tables are what separate databases already give.

## Consequences

- A host that maps two contexts onto one inbox table, for example two contexts on one database with the default table name, is refused at startup and must give one of them its own table.
- The residual stands: two spellings of one database are not detected, and a host that does this shares one table without being told.
- A pair with any part different is allowed and nothing is logged. Any other pair is refused at startup, including a pair with a part unknown on one side only, such as an empty database against a named one, or, on SQL Server and on every other provider except SQLite, a null schema against a named one. When an unnamed or unknown part is among the parts, the refusal also names the override: set `Initial Catalog`, or give the table an explicit schema. Contexts that rely on different login defaults are told apart the same way.
- Within one context, a later Command in the same attempt stays at-least-once on retry or redelivery, as ADR-0041 G2 states.
- The startup check is described in the initiative's solution design, `docs/initiatives/multi-context-reliability/solution-design.md`.
