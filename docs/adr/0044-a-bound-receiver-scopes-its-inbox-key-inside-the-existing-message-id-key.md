---
status: proposed
date: 2026-12-09
---

# A bound receiver scopes its inbox key inside the existing message id key

Two subscriptions on one topic deliver the same `MessageId`. The relational inbox keys `InboxMessage` on `MessageId` alone (`InboxMessageConfiguration`), so two Bound Receivers of one Event sharing an inbox store would read each other's delivery as a duplicate, and the second module's command would be skipped without an error. A delivery taken by a Bound Receiver is therefore recorded under the Receiver-Scoped Inbox Key, `<receiving path>|<MessageId>`, in the same string key column. A delivery taken by an unbound receiver keeps the bare `MessageId`. Initiative `modular-monolith-reliability`, issues #557 and #556.

## Considered options

- **A composite key column (`MessageId`, receiver).** Rejected: every host would apply a schema migration, including single-context hosts that gain nothing, which makes it a breaking change.
- **A separate `DbContext` per bound receiver.** Rejected as the rule: hosts whose modules share one database could not bind receivers. It remains a valid layout.
- **The receiving path folded into the existing key (chosen).** No schema change, and single-context hosts and unbound receivers are unchanged. The same derivation applies to the in-memory inbox and the Cosmos marker id.

## Consequences

- The derived key must fit the key column's length. The solution design states the length rule and the startup refusal for a receiving path too long to fit.
- Renaming a bound receiver's receiving path starts a new key space: a delivery already recorded under the old path is not recognised under the new one.
- Binding or unbinding an existing receiver switches its key form, with the same effect, for the deliveries in flight at the switch.
