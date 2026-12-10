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
rounds: 3
clean_round: false
---

# Review record: modular-monolith-reliability

## Reviewed documents

- docs/prds/modular-monolith-reliability.md
- docs/initiatives/modular-monolith-reliability/solution-design.md
- docs/adr/0044 to 0049 (the ADRs this pull request adds)
- docs/adr/0006 and docs/adr/0012 (amended by this pull request)
- src/Chatter.MessageBrokers/CONTEXT.md and src/Chatter.MessageBrokers.Reliability.EntityFramework/CONTEXT.md (glossary entries edited, not stamped)

## Rounds

### Round 1

Reviewed commit `5bda3ec8f2bfab82b15b26e8adbc14b57ee27740`. One cerebrate pass, on cerebrate's default model, covering the PRD, the solution design, ADRs 0044 to 0049 and the glossary entries, on angles A and B. Touches: yes (trust boundary and credentials, D2 and D3). Tool pass: the local review of the design run on `5bda3ec8f2bfab82b15b26e8adbc14b57ee27740`, clean, with findings 1552992d, 702a1fae, 6d2bb371 and f45d64ed rejected under recorded decisions. Not clean: 23 new findings.

### Round 2

Reviewed commit `dc3a028c8c36fb18ce4e63935c2f9ab1e7b31ed1`, previous `5bda3ec8f2bfab82b15b26e8adbc14b57ee27740`. One cerebrate pass on cerebrate's default model, covering the change since round 1, the round-1 fixes (all in place) and the decisions listed for veto. Tool pass: the local review of the round-1 fix run on `dc3a028c8c36fb18ce4e63935c2f9ab1e7b31ed1`, clean, with findings 49c35363 and 402256bb rejected under recorded decisions. Not clean: 12 new findings.

Diminishing-returns advisory: signals recurrence (the send-outside-a-Unit-of-Work surface R1-01 fixed draws R2-02, R2-03 and R2-04) and trend (severity falls from high to medium and low, while each fix adds surface). Option taken: accept the rest as recorded residuals. This round's findings are all fixed now, because each fix is a bounded document change. In round 3, a new finding that an existing safeguard already bounds is recorded as a residual rather than reopening the design. A realistic, high-impact finding is still fixed.

### Round 3

Reviewed commit `83ff867a85c062e6ca5ac2f1e3db4b00e9123b1e`, previous `dc3a028c8c36fb18ce4e63935c2f9ab1e7b31ed1`. One cerebrate pass on cerebrate's default model, covering the change since round 2, the round-2 fixes (all in place), the decisions listed for veto, and the local review finding left open when the round-2 fix run's last local review pass was skipped as too-large, which it judged closed. Tool pass: the round-2 fix run's local review escalated twice and its last pass, on `83ff867a85c062e6ca5ac2f1e3db4b00e9123b1e`, was skipped as too-large, with findings a7e55c87, 3043da7d and a4c87e14 rejected under recorded decisions. Not clean: 7 new findings. Cap reached: the initiative is split before its docs merge, at the maintainer's choice, after this round's fixes land.

Diminishing-returns advisory: signals recurrence (the outbox dispatch surface that R2-04, R2-05 and the round-2 escalations fixed draws R3-01, R3-02, R3-03, R3-05 and R3-06) and bounded edge cases (each low finding names the safeguard that bounds it). Option taken: per the round-2 advisory, the bounded lows are fixed where the fix is a document change, without reopening any decision, and the one realistic high-impact finding is fixed at the source. The maintainer chose to record this round, fix it, and then split the initiative, because this is round 3 and the cap is reached.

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
| R2-01 | 2 | confirm | medium | fixed | Touches is yes, the tool passes are recorded, the D3 label is corrected to D2, and ADR-0006, ADR-0012 and the CONTEXT.md files are listed. |
| R2-02 | 2 | confirm | medium | fixed | D10 covers a host's own IMaxReceivesExceededAction and its supported route, the Failure-modes sentence is narrowed to dispatch-time sends, and a README note and a verification row are added. |
| R2-03 | 2 | confirm | medium | fixed | The startup check refuses a RoutingSlipBehavior registered before the reliability behaviours, with a verification row; the single-context counterpart is noted under #560. |
| R2-04 | 2 | confirm | medium | fixed | In multi-context mode the forwarding router and outbox refuse a send with no open Unit of Work in their own scope, whatever the context count. ADR-0047 is amended. |
| R2-05 | 2 | confirm | medium | fixed | UnitOfWork<TContext> restores only the IPersistanceTransaction entry it overwrote and sets "CurrentTransactionId" to its own transaction id; the delivery-scope dispatcher effect is documented, with verification rows. |
| R2-06 | 2 | confirm | medium | fixed | The binding methods share the existing Core bodies including the ServiceBusReceiverRegistry call, the maxConcurrentCalls variant is stated, and a session-receiver row is added. |
| R2-07 | 2 | confirm | low | fixed | A shared `:memory:` SqliteConnection instance is refused, with a fact. |
| R2-08 | 2 | confirm | low | fixed | Started receiving paths are compared case-insensitively, with a verification case. |
| R2-09 | 2 | confirm | low | fixed | Seam 6 raises the matching pins and adds the SqlClient and Pkcs pins. |
| R2-10 | 2 | confirm | low | fixed | Multi-context glossary sentences follow the pin lists, are marked decided and not yet pinned, and carry corrected citations. |
| R2-11 | 2 | confirm | low | fixed | Exempted-command staging and event-handler refusal are qualified. |
| R2-12 | 2 | confirm | low | fixed | The ADR-0006 amendment is dated and conditional, the text says "binding methods", and the PRD criterion excludes the Error Queue forward. |
| R3-01 | 3 | confirm | high | fixed | Pre-commit publish by a same-scope nested command is named under Outbox dispatch and fixed at the source: only the Unit of Work that began the transaction has its batch processed, after commit, with a fact for a caller failure. Inherited defect tracked as #561. |
| R3-02 | 3 | confirm | low | fixed | The finally uses the transaction id captured at begin or adopt. |
| R3-03 | 3 | confirm | low | fixed | The IPersistanceTransaction put-back is pinned by a fact or dropped, and the id lag is stated. |
| R3-04 | 3 | confirm | low | fixed | R2-05's Note and the veto list now state the landed restore rule. |
| R3-05 | 3 | confirm | low | fixed | The post-commit throw from GetUnprocessedBatch and single-context IUnitOfWork outside a handler are named under Outbox dispatch and Failure modes. |
| R3-06 | 3 | confirm | low | fixed | Verification row 240 is corrected, and a fact drives a failed or cancelled publish through OutboxProcessingBehavior after commit. |
| R3-07 | 3 | confirm | low | fixed | The PRD and the CHANGELOG note state the batch stamp's single-context effect. |

## Decisions taken, listed for veto

- D2 (design run): the open Unit of Work record is kept per async call flow, set on entry and restored on exit. Strong recommendation. Touches: no scope, ADR amendment, trust, credentials or merge path.
- R1-01: the Error Queue forward bypasses the outbox and routes through the broker router in multi-context mode; event-handler and top-level exempt sends outside a Unit of Work are refused and documented. Strong recommendation from the round-1 pass. Touches: scope (event handlers in a multi-context host send through an in-process command, not directly).
- R1-08: the binding overload shape prefers a distinct method name. Recommendation. Touches: none of scope, ADR amendment, trust, credentials or merge path.
- R1-12: the mixed-mode refusal cases go in a new test class rather than redefining the unchanged-tests oracle. Recommendation. Touches: none.
- R1-23: the open-context stack is flow-static rather than narrowing ADR-0047's sentence. Recommendation. Touches: none.
- R1-09, R1-10: amend ADR-0012 and ADR-0006. Strong recommendation. Touches: ADR amendment.
- Routing slip (round-1 fix run): the next-step send is staged in the command's own outbox when the routing slip runs inside reliability, and a routing slip registered before the reliability behaviours is refused at startup (R2-03). Strong recommendation. Touches: none.
- Ports follow only a transaction opened in their own DI scope; another scope's open transaction counts only toward the Cross-Context Dispatch refusal (round-1 fix run). Strong recommendation. Touches: none.
- R2-04: in multi-context mode the forwarding router and outbox refuse with no open Unit of Work whatever the context count; the one-context shortcut stays for IUnitOfWork only. Strong recommendation. Touches: an ADR amendment (ADR-0047, proposed).
- R2-05, as landed in the round-2 fix run: UnitOfWork<TContext> restores only the IPersistanceTransaction entry it overwrote and sets "CurrentTransactionId" to its own captured transaction id. Strong recommendation. Touches: none; it also changes single-context behaviour for nested scopes, which is in scope as a fix.
- Round-2 diminishing-returns option: accept bounded edge cases as recorded residuals in round 3. Recommendation. Touches: none.
- Nested same-context handler sends (round-2 fix run, local review): the relational outbox stamps each row with the id of the transaction its own context holds open, not the id read from the shared TransactionContext entry, so a nested handler's context sends staged in the caller's outbox carry the caller's batch id. Strong recommendation. Touches: an ADR amendment (ADR-0047, proposed). It also changes single-context behaviour for nested scopes, which is in scope as a fix. The D8 and R1-14 decision is unchanged; who publishes rows committed through IUnitOfWork<TContext> outside a handler is stated in the solution design's Outbox dispatch bullet.
- Outbox dispatch (round-2 fix run, remediation of local review): who publishes a committed outbox row, and when the polling processor is needed, is stated once, in the solution design's Outbox dispatch bullet; the PRD, ADR-0047 and the design elsewhere state no such promise. This narrows the stamp decision above to its batch-id invariant, chosen over patching each statement. Strong recommendation. Touches: an ADR amendment (ADR-0047, proposed).
- Round-2 fix run: each outbox row is stamped with the id of the transaction its own context holds open, so the caller's outbox behaviour dispatches a nested same-context handler's sends. Strong recommendation. Touches: none.
- Round-2 fix run: rows committed through IUnitOfWork<TContext> outside a handler are dispatched only by the enabled poller, and who publishes a committed row is stated once. Strong recommendation. Touches: none.
- Round-2 fix run: each Azure Service Bus binding method has a per-subscription concurrency sibling. Recommendation. Touches: none.
- R3-01: only the Unit of Work that began the transaction has its outbox batch processed, after its commit. Strong recommendation. Touches: none; it changes today's single-context behaviour for in-process nested commands (#561).
- R3-01 mechanism (round-3 fix run): OutboxProcessor.ProcessBatch makes no attempt while its store reports an open transaction, chosen over an adopting Unit of Work clearing "CurrentTransactionId". Strong recommendation. Touches: none; it changes the core OutboxProcessor for hosts whose store reports an open transaction (#561).
- R3-03 (round-3 fix run): the IPersistanceTransaction put-back is kept, pinned by a fact, with the id lag stated, because dropping it would reopen R2-05. Strong recommendation. Touches: none.

## Decisions asked

- Round 3, cap reached: record round 3, fix it, then split the initiative, or raise the cap, or split now. Maintainer's answer: A (record round 3, fix everything, then split).
- Round 2, cap: the maintainer authorized a 4th round; not possible, because the engines enforce the 3-round cap.
