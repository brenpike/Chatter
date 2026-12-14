---
status: proposed
date: 2026-12-09
---

# The Delivery Entry is kept per receive attempt and per context

ADR-0041 gates one message per receive attempt: the Delivery Entry, the first message the Inbox sees on the delivery's context in that attempt. `BrokeredMessageReceiver.BeginReceiveAttempt` installs a fresh `InboxDeliveryEntry` before each attempt dispatches anything. In multi-context mode one delivered Event can have handlers that dispatch one Command to module A and one to module B. With a single entry per attempt, B's Command would pass the Inbox ungated and re-run on every recovery retry or redelivery. The Delivery Entry is therefore kept per receive attempt and per context. Each registered context admits its own first message in each attempt, and that message is gated in its own context's inbox. Initiative `multi-context-reliability`, issue #556.

Each context's inbox must be its own table. Both contexts record a delivery under the same key, the bare `MessageId`, so a shared table would let A's marker skip B's Command without an error.

For each pair of registered contexts, startup compares where their models map `InboxMessage`, and separately `OutboxMessage`, in three parts: data source, database and table identity. Each part is equal, different or indeterminate. The data source and database are read from `DbConnection.DataSource` and `DbConnection.Database` without opening the connection. A part left unnamed on both sides is equal; a part unknown on one side only is indeterminate. An empty `Database` on both sides is equal, and an empty `Database` against a named one is indeterminate. Two contexts reporting `:memory:` over one `DbConnection` instance have an equal data source; `:memory:` on different instances is different.

Table identity is the table as each context's own provider writes it: `ISqlGenerationHelper.DelimitIdentifier(tableName, schema)` over the table name and schema that context's model maps, with the helper resolved from that context's own service provider, compared ordinal ignoring case, so two table names that differ only in letter case are equal. Equal qualified identities are equal. Otherwise, when the unqualified forms, `DelimitIdentifier(tableName, null)`, are equal and at least one side's model schema is null, table identity is indeterminate, because the default schema depends on the login. Otherwise it is different. The rule names no provider: a provider that ignores the schema, such as SQLite, writes one identity whatever schemas are configured, so the two identities compare equal. A context's provider writes schemas when, on its own `ISqlGenerationHelper`, `DelimitIdentifier(tableName, "<probe>")` differs from `DelimitIdentifier(tableName, null)`. When both model schemas are null on a provider that writes schemas, the two qualified identities are equal even though each login's default schema can place the table elsewhere.

A pair with any part different is allowed and nothing is logged. Any other pair is refused at startup. The refusal names both contexts, the table, the data source and the database, and never the connection string. When a part is unnamed, unknown or indeterminate, it also names the override: set `Initial Catalog`, or give the table an explicit schema. When both model schemas are null and a context's provider writes schemas, the refusal also names the explicit-schema override. So two contexts on one named SQL Server database with one table name and both schemas null are refused, naming the explicit-schema override, and a provider that ignores the schema, such as SQLite, names no override. One database under two spellings, such as a host alias and an IP address, is not detected. Under an accent-insensitive collation, two table names that differ only by accent can resolve to one table while the ordinal ignore-case comparison calls them different, so such a pair is allowed without being told.

The explicit schema is also how a host whose contexts rely on different login defaults tells them apart.

This refines ADR-0041 and leaves it unchanged. Its G1 to G4 hold per context, and a single-context host has one context, so its Delivery Entry is exactly the one ADR-0041 describes.

## Considered options

- **One Delivery Entry per receive attempt and per context (chosen).** Each module's first Command in an attempt is gated in its own inbox. A nested in-process dispatch on the same context still passes through, as ADR-0041 requires.
- **One Delivery Entry per receive attempt, as today.** Rejected: the second module's Command is never gated, so a retry re-runs it. User story 9 asks for the opposite.
- **Gate every Command.** Rejected for the reasons ADR-0041 records: a gated handler's own nested dispatch would read its parent's claim and be skipped.
- **Prefix the inbox key with the context, so contexts may share a table.** Rejected: it changes the inbox key form of every multi-context Command, uses up key length, and renaming a context would start a new key space. Separate tables are what separate databases already give.
- **Compare the model-declared schema and table name as strings, with a rule per provider.** Rejected: a provider that ignores or rewrites a schema passes while its contexts share one table, as SQLite does by ignoring every configured schema, and each provider needs its own hand-written rule. Asking each context's own provider how it writes the table covers every provider by construction.

## Consequences

- A host that maps two contexts onto one inbox table, for example two contexts on one database with the default table name, is refused at startup and must give one of them its own table. That includes two contexts whose table names differ only in letter case, and two contexts whose provider ignores the schemas they configure.
- The residual stands: two spellings of one database are not detected, and a host that does this shares one table without being told. Under an accent-insensitive collation, two table names that differ only by accent can resolve to one table while the ordinal ignore-case comparison calls them different, so such a pair is allowed without being told.
- A pair with any part different is allowed and nothing is logged. Any other pair is refused at startup, including a pair with an indeterminate part, such as an empty database against a named one, or a null schema against a named one on a provider that writes the schema. Such a refusal also names the override. A pair refused with both model schemas null on a provider that writes schemas, such as two contexts on one named SQL Server database with one table name, also names the explicit-schema override.
- Within one context, a later Command in the same attempt stays at-least-once on retry or redelivery, as ADR-0041 G2 states.
- The startup check is described in the initiative's solution design, `docs/initiatives/multi-context-reliability/solution-design.md`.
