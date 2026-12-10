---
stamps:
  - path: docs/prds/modular-monolith-reliability.md
    blob: 5c12e8d21cee91784de5ccd53dbbdfeb05b39ec8
  - path: docs/initiatives/modular-monolith-reliability/solution-design.md
    blob: d06183d78e8bf52630dfc02c68c1a3fdb83c880e
  - path: docs/adr/0044-a-bound-receiver-scopes-its-inbox-key-inside-the-existing-message-id-key.md
    blob: 0c4d256d4611b575d5edc9b8b09c43a347d71f72
  - path: docs/adr/0045-a-command-never-dispatches-in-process-to-a-command-of-another-context.md
    blob: aff23631cda13d4d1d0a913d8f2788d5b16c22ed
  - path: docs/adr/0046-each-command-runs-on-the-one-context-the-relational-reliability-registry-maps-it-to.md
    blob: 339c403ba279504865522892c5296420f9e85b23
  - path: docs/adr/0047-the-non-generic-reliability-ports-forward-to-the-unit-of-work-open-for-the-running-command.md
    blob: a99bde5f3ac9b11f08159d2a9bc8b61dc25dadf6
  - path: docs/adr/0048-the-delivery-entry-is-kept-per-receive-attempt-and-per-context.md
    blob: e3791d6643a1c192458035b7c46d85769c4738f7
  - path: docs/adr/0049-a-bound-receiver-filters-the-handlers-the-event-dispatcher-resolves-for-its-delivery.md
    blob: ee1442cc4d33d0caf5453c4794a6393f2f106878
verdict: fail
open:
  critical: 0
  high: 0
  medium: 0
  low: 0
rounds: 1
clean_round: false
---

# Review record: modular-monolith-reliability

## Reviewed documents

- docs/prds/modular-monolith-reliability.md
- docs/initiatives/modular-monolith-reliability/solution-design.md
- docs/adr/0044 to 0049 (the ADRs this pull request adds)

## Rounds

### Round 1

Reviewed commit `5bda3ec8f2bfab82b15b26e8adbc14b57ee27740`. One cerebrate pass, on cerebrate's default model, covering the PRD, the solution design, ADRs 0044 to 0049 and the glossary entries, on angles A and B. No local review tool pass: the design touches no trust boundary, credentials or merge path. Not clean: 23 new findings.

## Findings

| ID | Round | Angle | Severity | Disposition | Note |
| --- | --- | --- | --- | --- | --- |
| R1-01 | 1 | B | high | fixed | Error Queue forward, routing slip, event-handler and top-level exempt sends outside a Unit of Work: decided per path. The Error Queue forward bypasses the outbox in multi-context mode, and event-handler and top-level exempt sends are refused and documented. A two-context Error Queue test is added. The inherited single-context loss is #560. |
| R1-02 | 1 | B | high | fixed | A null or whitespace MessageId keeps the raw id, so the existing bypass applies. Pinned in-memory and relational. |
| R1-03 | 1 | A | medium | fixed | GetInboxKey is a static extension with a fallback. The receiver message type is recorded without a new interface member. |
| R1-04 | 1 | A | medium | fixed | Per-context EntityFrameworkReliabilityOptions through factory registrations, proved with two different windows. |
| R1-05 | 1 | B | medium | fixed | The length check derives the started path with the PathBuilder, pinned with a subscription case. |
| R1-06 | 1 | B | medium | fixed | Bound and unbound receivers of one Event type are refused at startup. |
| R1-07 | 1 | B | medium | fixed | Two receivers on one started path are refused when either is bound. |
| R1-08 | 1 | A | medium | fixed | The binding overload signature is pinned so no existing call shape binds to it, with a compile-level test. |
| R1-09 | 1 | A | medium | fixed | ADR-0012 is amended from ADR-0049, and the CQRS README line and the EventDispatcher remarks are added to the seams. |
| R1-10 | 1 | A | medium | fixed | ADR-0006 is amended to single-context mode, cited from ADR-0046 and D1, and both EF CONTEXT.md entries are updated. |
| R1-11 | 1 | B | medium | fixed | Verification rows added for the five unproven behaviours. |
| R1-12 | 1 | B | medium | fixed | The mixed-mode refusal cases move to a new test class, so the unchanged-tests oracle holds. |
| R1-13 | 1 | B | medium | fixed | Stack entries are closed in the finally and readers skip closed entries, with a fact for a flow that outlives its Unit of Work. |
| R1-14 | 1 | B | medium | fixed | Per-context drains only with the poller enabled. Documented, and tested for an IUnitOfWork<TContext> row. |
| R1-15 | 1 | A | low | fixed | Only README line 191 is corrected. |
| R1-16 | 1 | B | low | fixed | The DispatchReceivedMessageAsync coverage statement is corrected, and multi-Event receivers are stated as outside binding. |
| R1-17 | 1 | B | low | fixed | A Bound Receiver whose started path contains the separator is refused at startup. |
| R1-18 | 1 | A | low | fixed | HasBeenReceived takes the inbox key, and the forwarding inbox implements and forwards the facet. |
| R1-19 | 1 | B | low | fixed | The schema is normalized, in-memory sources are treated as distinct, and a fact covers each. |
| R1-20 | 1 | A | low | fixed | The registry check skips keyed descriptors before it reads ImplementationType. |
| R1-21 | 1 | A | low | fixed | The Bound Receiver and Delivery Entry glossary entries are updated. |
| R1-22 | 1 | B | low | fixed | Seam 6 names the test project references it needs. |
| R1-23 | 1 | B | low | fixed | The open-context stack is flow-static (AsyncLocal) for the refusal check, with a cross-scope test. |

## Decisions taken, listed for veto

- D3 (design run): the open Unit of Work record is kept per async call flow, set on entry and restored on exit. Strong recommendation. Touches: no scope, ADR amendment, trust, credentials or merge path.
- R1-01: the Error Queue forward bypasses the outbox and routes through the broker router in multi-context mode; event-handler and top-level exempt sends outside a Unit of Work are refused and documented. Strong recommendation from the round-1 pass. Touches: scope (event handlers in a multi-context host send through an in-process command, not directly).
- R1-08: the binding overload shape prefers a distinct method name. Recommendation. Touches: none of scope, ADR amendment, trust, credentials or merge path.
- R1-12: the mixed-mode refusal cases go in a new test class rather than redefining the unchanged-tests oracle. Recommendation. Touches: none.
- R1-23: the open-context stack is flow-static rather than narrowing ADR-0047's sentence. Recommendation. Touches: none.
- R1-09, R1-10: amend ADR-0012 and ADR-0006. Strong recommendation. Touches: ADR amendment.

## Decisions asked

- None this round.
