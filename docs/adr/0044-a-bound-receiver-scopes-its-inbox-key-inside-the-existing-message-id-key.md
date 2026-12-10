---
status: proposed
date: 2026-12-09
---

# A bound receiver scopes its inbox key inside the existing message id key

Two subscriptions on one topic deliver the same `MessageId`. The relational inbox keys `InboxMessage` on `MessageId` alone (`InboxMessageConfiguration`), so two Bound Receivers of one Event sharing an inbox store would read each other's delivery as a duplicate, and the second module's command would be skipped without an error. A delivery taken by a Bound Receiver is therefore recorded under the Receiver-Scoped Inbox Key, `<receiving path>|<MessageId>`, in the same string key column. A delivery taken by an unbound receiver keeps the bare `MessageId`.

Two rules keep the derived key sound:

- **A missing id is not prefixed.** A delivery whose `MessageId` is null or whitespace keeps that raw id, even when a Bound Receiver takes it. Prefixing would turn a missing id into a non-empty key, so each inbox handles the delivery as it handles a missing id today: the relational inbox runs the handler without recording the delivery, and the in-memory inbox refuses it.
- **The receiving path holds no separator.** A Bound Receiver whose started receiving path contains `|` is refused at startup. Without that rule two different pairs of path and id could derive the same key: path `a|b` with id `c` and path `a` with id `b|c` both give `a|b|c`. A path free of `|` ends at the key's first `|`, so the pair is recoverable from the key whatever the id holds.

Initiative `bound-receivers`, issue #557.

## Considered options

- **A composite key column (`MessageId`, receiver).** Rejected: every host would apply a schema migration, including hosts with no Bound Receiver, which gain nothing, and that makes it a breaking change.
- **A separate `DbContext` per bound receiver.** Rejected as the rule: hosts whose modules share one database could not bind receivers, and neither could a single-context host. It remains a valid layout in a multi-context host, which depends on the multi-context-reliability initiative (#562).
- **The receiving path folded into the existing key (chosen).** No schema change, and unbound receivers are unchanged. The same derivation applies to the in-memory inbox. The Cosmos tier does not derive the key in this initiative. Two Bound Receivers of one Event can reach one Cosmos container, or the standalone Cosmos inbox, and would collide on the marker id, so a host that configures a Bound Receiver alongside a Cosmos inbox, standalone or document-tier, is refused at startup, naming both.

## Consequences

- The derived key must fit the key column's length. The length rule, the startup refusal for a receiving path too long to fit and the receive-time failure for a longer key are in the initiative's solution design, `docs/initiatives/bound-receivers/solution-design.md` (Contracts and seams: Inbox key).
- The inbox reads the key through a public accessor on the message broker context, and an inbox reports its key column length through a public facet, both additive in `Chatter.MessageBrokers`. They are described in the solution design (Decisions: D6).
- A delivery with a null or whitespace `MessageId` gets no Receiver-Scoped Inbox Key, so it is no more deduplicated under a Bound Receiver than under an unbound one. The rule is in the solution design (Contracts and seams: Inbox key).
- A Bound Receiver whose receiving path contains `|` cannot start; the host renames the path or leaves the receiver unbound. The startup refusal is in the solution design (Contracts and seams: Inbox key).
- A host that uses a Cosmos inbox cannot bind a receiver until the Cosmos tier derives the key. The refusal is described in the solution design (Decisions: D7).
- Renaming a bound receiver's receiving path starts a new key space: a delivery already recorded under the old path is not recognised under the new one.
- Binding or unbinding an existing receiver switches its key form, with the same effect, for the deliveries in flight at the switch.
- The key applies in a single-context host as it stands. In a multi-context host, which depends on the multi-context-reliability initiative (#562), each context's inbox gates its own first command of a receive attempt (ADR-0048, proposed in the multi-context-reliability initiative) and records it under the delivery's inbox key, so a Bound Receiver's deliveries use the Receiver-Scoped Inbox Key in each such inbox, and the key must fit each registered context's inbox key column.
