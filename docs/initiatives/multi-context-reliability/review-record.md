---
stamps:
  - path: docs/prds/multi-context-reliability.md
    blob: f72123f3470c9859c962031a7938de54d22c39bf
  - path: docs/initiatives/multi-context-reliability/solution-design.md
    blob: f7035ddc858da9fc8d8ee66f6f9d85eff2778ee3
  - path: docs/adr/0006-two-tier-reliability-relational-ambient-tx-vs-nosql-stage-then-commit.md
    blob: 89371b7b3f385a23713f27717cd7d064074391ed
  - path: docs/adr/0045-a-command-never-dispatches-in-process-to-a-command-of-another-context.md
    blob: cd052af35068229ac5b967fb195702dfb047ac96
  - path: docs/adr/0046-each-command-runs-on-the-one-context-the-relational-reliability-registry-maps-it-to.md
    blob: 87663882befd2bd209636860d781ac6d4b3b3dbc
  - path: docs/adr/0047-the-non-generic-reliability-ports-forward-to-the-unit-of-work-open-for-the-running-command.md
    blob: 99a6a2a84ea04070ff42b119899627cb6ed9e74f
  - path: docs/adr/0048-the-delivery-entry-is-kept-per-receive-attempt-and-per-context.md
    blob: 85c5e05553eedba0bcdca9a6aaa2c539e165d8a0
verdict: fail
open:
  critical: 0
  high: 0
  medium: 0
  low: 0
rounds: 2
clean_round: false
---

# Design review record: Multi-context relational reliability

This is the initiative's first design review record. The stamps are the blobs at `59794294c3144300461b6de2d7b8188b785b32ce`, the commit round 1 reviewed, read with `git ls-tree --full-tree <commit> -- <path>`. A record with `verdict` `fail` keeps its stamps; only the record that sets `verdict` `pass` re-stamps, to the commit its clean pass reviewed.

## Reviewed documents

Round 1 reviewed commit `59794294c3144300461b6de2d7b8188b785b32ce`. Round 2 reviewed commit `ceebeaa60a2a729635ad17c0351e4e8ff311d2a2`, the change from `59794294c3144300461b6de2d7b8188b785b32ce` to it and the round 1 fixes; the stamps stay at round 1's commit, because round 2 did not pass. The stamped documents are:

- `docs/prds/multi-context-reliability.md`, the PRD.
- `docs/initiatives/multi-context-reliability/solution-design.md`, the solution design.
- `docs/adr/0006-two-tier-reliability-relational-ambient-tx-vs-nosql-stage-then-commit.md`, ADR-0006, for its "Clarifying amendment — the one-`DbContext` rule governs single-context mode".
- `docs/adr/0045-a-command-never-dispatches-in-process-to-a-command-of-another-context.md`, ADR-0045.
- `docs/adr/0046-each-command-runs-on-the-one-context-the-relational-reliability-registry-maps-it-to.md`, ADR-0046.
- `docs/adr/0047-the-non-generic-reliability-ports-forward-to-the-unit-of-work-open-for-the-running-command.md`, ADR-0047.
- `docs/adr/0048-the-delivery-entry-is-kept-per-receive-attempt-and-per-context.md`, ADR-0048.

The glossary changes in `src/Chatter.MessageBrokers/CONTEXT.md` and `src/Chatter.MessageBrokers.Reliability.EntityFramework/CONTEXT.md` were reviewed but are not stamped: a stamp names only the PRD, the solution design, an ADR or a UI prototype file. The PRD says `**UI:** no`, so the initiative has no UI prototype to review or stamp.

## Rounds

### Round 1

Reviewed commit `59794294c3144300461b6de2d7b8188b785b32ce`, the whole documents (no record of the initiative has passed).

- Reviewer `hivemind:cerebrate`, one pass on its default model. It covered the whole PRD, the solution design, the ADR-0006 amendment, ADRs 0045 to 0048 and the glossary changes, and raised R1-01 to R1-15.
- The local review tool pass was not run, although `touches` was yes: D2 touches trust, and D3 and the shared-table decision touch credentials, so the round needed one `hivemind:adaptation-cycle` pass or a recorded skip (R2-02, R2-13).

The round was not clean: 15 new findings (2 high, 4 medium and 9 low), all fixed in this fix run.

Diminishing-returns check: no signal fired (first round).

### Round 2

Reviewed commit `ceebeaa60a2a729635ad17c0351e4e8ff311d2a2`, the change from `59794294c3144300461b6de2d7b8188b785b32ce` and the fixes to R1-01 to R1-15. `touches` was yes: D2 touches trust, and D3 and the shared-table decision touch credentials.

- Reviewer `hivemind:cerebrate`, one pass on its default model, over the diff, the round 1 fixes and every decision listed for veto, judged again.
- Local review tool pass, `hivemind:adaptation-cycle` on the tool's default model, with base `59794294c3144300461b6de2d7b8188b785b32ce`, iteration 2 and the fixed design-review focus.

Together the two passes raised R2-01 to R2-13. The round was not clean: 13 new findings (3 high, 5 medium and 5 low), all fixed in this fix run.

Diminishing-returns advisory: the recurrence signal fired on two surfaces fixed in round 1, the shared-table check (R1-09, now R2-01 and R2-09) and the forwarding-port check (R1-01, now R2-03 and R2-10). No trend or bounded-edge-case signal fired. Option taken, listed for veto: keep going while a realistic, high-impact finding is open (R2-08, R2-09 and R2-10 are high).

## Findings

| ID | Round | Angle | Severity | Disposition | Note |
| --- | --- | --- | --- | --- | --- |
| R1-01 | 1 | A | high | fixed | `AddMessageBrokers` overwrote the forwarding `IOutboxProcessor`. The solution design's Seam 1 now changes the unconditional `AddScoped<IOutboxProcessor, OutboxProcessor>()` to `AddIfNotRegistered`, listed under Components and Existing-path coverage; Multi-context registration states the README registration order; Startup checks gain a port facet check naming the port; D8 and Verification strategy add the README-order host test. |
| R1-02 | 1 | A | high | fixed | The Error Queue bypass could never engage behind the public sealed `OutboxBrokeredMessageRouter`. The solution design's Components, Multi-context registration, Sends outside a Unit of Work and D9 now register a new internal EF forwarding router that implements the bypass facet; the port facet check refuses a router without it, and Verification strategy asserts the resolved router carries the facet. |
| R1-03 | 1 | A | medium | fixed | No `ICommandHandler<>` type exists. The solution design's Unmapped check now reads non-keyed `IMessageHandler<T>` descriptors whose closed `T` implements `ICommand`, skipping keyed and open-generic ones; Context and code truth names `CqrsExtensions.ScanCommandHandlers`, and the verification row is corrected. |
| R1-04 | 1 | A | medium | fixed | The first-attempt guard stops publishing for a single-context host that begins its own transaction and runs without the drain. The PRD's third change and success metric state the exception and the `WithOutboxPollingProcessor` migration; the solution design adds the Single-context exception under Outbox dispatch, D6, Existing-path coverage, a Seam 1 `Changed` CHANGELOG entry and the 0.x Versioning note. |
| R1-05 | 1 | B | medium | fixed | A context mapping no `InboxMessage` or `OutboxMessage` failed every handled command after commit. The solution design's Startup checks and Components add the Unmapped reliability entity refusal, naming the context and each missing entity, with its Failure modes entry and an EF unit verification row. |
| R1-06 | 1 | B | medium | fixed | The SQLite nested-DI-scope proofs cannot run under `BEGIN IMMEDIATE`. The solution design's Verification strategy moves every same-context new-DI-scope proof, including the put-back fact, to the SQL Server suite (`[RequiresDockerFact]`), and Optional capabilities and Seam order say why. |
| R1-07 | 1 | B | low | fixed | The exempt selection's behaviour was unstated. The solution design's Selection facet now says all three behaviours only call `next()`, with no Unit of Work, no Delivery Entry slot and no `ProcessBatch` call; Lifecycle matches, and Verification strategy adds a top-level exempt test and a core unit test. |
| R1-08 | 1 | B | low | fixed | A host's own `IMaxReceivesExceededAction` is shared by concurrent workers. The solution design's Sends outside a Unit of Work says the action creates a DI scope per `ExecuteAsync` and resolves `IUnitOfWork<TContext>` and the ports from it, and Seam 3's README states the rule. |
| R1-09 | 1 | B | low | fixed | Unknown database or schema values could refuse a valid host with no override. The solution design's Startup checks warn when only one side is unknown and refuse a pair that leaves both unnamed alike, naming the `Initial Catalog` or explicit-schema override (Q1); ADR-0048, D3, Trust boundaries, Failure modes and Verification strategy match. |
| R1-10 | 1 | A | low | fixed | Two contexts could share one `OutboxMessage` table. The solution design extends the shared-table refusal to `OutboxMessage` under the same rules, in Startup checks, Components, D3, D7 and Failure modes, with an EF unit verification row. |
| R1-11 | 1 | A | low | fixed | The glossary gave every multi-context context a Retention Purge. `src/Chatter.MessageBrokers.Reliability.EntityFramework/CONTEXT.md` (Retention Purge and Relationships) now says only a context configured with `WithRetention` gets one; any other gets default options and no purge. |
| R1-12 | 1 | A | low | fixed | Two sentences ignored `InMemoryBrokeredMessageOutbox.SendToOutbox`. The solution design's State and ownership row is scoped to the relational outbox, and Existing-path coverage lists the in-memory outbox as still reading the `IPersistanceTransaction` entry and not covered by the guard, so #561 persists for it. |
| R1-13 | 1 | A | low | fixed | ADR-0034 was cited for transaction adoption. ADR-0045, ADR-0047 paragraph 2, the PRD's Implementation Decisions and the solution design's D4 now cite ADR-0006's "Clarifying amendment — per-invocation commit ownership on the unit of work", and ADRs relied on keeps ADR-0034 for the change tracker only. |
| R1-14 | 1 | A | low | fixed | The `Chatter.SqlChangeFeed` README says change-feed handlers can send. The solution design's Seam 3 adds a qualifying sentence there with an absolute link to the EF README's `### Sends outside a Unit of Work` section and a CHANGELOG entry, and Versioning decides a patch bump for `Chatter.SqlChangeFeed`. |
| R1-15 | 1 | A | low | fixed | A repeated `WithRelationalReliability` call was undefined. The solution design's Multi-context registration adds Repeated calls (merge, with the refusals applied across calls, staged per ADR-0032) and new D10; Components, State and ownership, Lifecycle, Failure modes and Verification strategy match. |
| R2-01 | 2 | confirm | medium | fixed | The R1-09 rules read as triggers for the whole pair, so two different named databases with null schemas were refused, and other providers were unstated. ADR-0048 paragraph 2, the solution design's Startup checks (Shared inbox or outbox table) and D3 now compare four parts, data source, database, schema and table name, each equal, different or indeterminate; on every provider other than SQLite a null schema against a named one is indeterminate. Verification strategy adds the two-named-databases and different-table-name cases. Shares R2-09's fix. |
| R2-02 | 2 | confirm | medium | fixed | Round 1 skipped the local review tool pass on a false premise, though `touches` was yes. Fixed by this record edit: the Round 1 line under Rounds records that the pass was not run although `touches` was yes, and Round 2 ran it. |
| R2-03 | 2 | confirm | low | fixed | The port facet check covered four of the five forwarding ports, leaving out `IBrokeredMessageOutbox`. Same defect as R2-10, fixed there. |
| R2-04 | 2 | confirm | low | fixed | `AddIfNotRegistered` counts keyed descriptors, so a keyed-only `IOutboxProcessor` suppressed the non-keyed default. Same defect as R2-11, fixed there. |
| R2-05 | 2 | confirm | low | fixed | The Single-context exception had no verification row and missed a transaction a host behaviour begins. The solution design's Outbox dispatch (After commit, Single-context exception), Existing-path coverage, D6 and Versioning, and the PRD's third change and success metric, now cover any transaction already open on the context when the command's Unit of Work starts; Verification strategy adds the single-context SQLite fact in one DI scope, with the drain off and on. |
| R2-06 | 2 | confirm | low | fixed | The EF README and CHANGELOG were left without the Single-context exception. The solution design's Seam order step 2 now qualifies README step 3 under `## Outbox` and the Unit of Work Features bullet, adds the exception and the `WithOutboxPollingProcessor` migration to `## Upgrading`, adds an EF CHANGELOG entry, and depends on Seam 1. |
| R2-07 | 2 | confirm | low | fixed | The shared-table residual cited ADR-0048 for the outbox side and kept the Warning-and-share tail. Fixed by this record edit: Residuals cites the solution design's Startup checks and Failure modes for the outbox side and states the bounded impact under the outcome rule. |
| R2-08 | 2 | review | high | fixed | A Recovery retry dispatched `context.InMemory()` through the first attempt's disposed `IMessageDispatcher`. The solution design's Context and code truth (Dispatcher across receive attempts), Components (Per-attempt dispatcher), Lifecycle (Receive attempt), Existing-path coverage, Seam order steps 1 and 3 and Versioning now replace the delivery's `IMessageDispatcher` at each scoped receive attempt, in `ScopedReceivedMessageDispatcher` and `ChangeFeedReceiver`; Verification strategy adds the receiver-plus-DI `context.InMemory()` test and a `Chatter.SqlChangeFeed.Tests` fact. |
| R2-09 | 2 | review | high | fixed | The Warning-only rule let one module's inbox marker suppress another's command, and one module's drain run over another's outbox rows. ADR-0048 paragraph 2 and Consequences, the solution design's Startup checks, Trust boundaries, Failure modes, D3 and Verification strategy now allow a pair with any part different and refuse any other, naming the override when a part is unnamed or unknown; the Warning-and-share tail is gone. |
| R2-10 | 2 | review | high | fixed | A later registration could replace `IBrokeredMessageOutbox` while the startup check passed. The solution design's Components, Multi-context registration (Registration order), Startup checks (Forwarding port check), Failure modes and D8 now check all five forwarding ports by resolved type against what the multi-context entry registered, and the forwarding router holds the forwarding outbox by its own type; Verification strategy adds the refusal for a later replacement of only `IBrokeredMessageOutbox`. |
| R2-11 | 2 | review | medium | fixed | A host with only a keyed `IOutboxProcessor` lost the non-keyed default. The solution design's Components (Outbox processor registration), Multi-context registration, Existing-path coverage, Seam order step 1 and D8 now register `OutboxProcessor` only when no non-keyed `IOutboxProcessor` descriptor exists, tested with `IsKeyedService` first in `Chatter.MessageBrokers`; Verification strategy adds the keyed-only test. |
| R2-12 | 2 | review | medium | fixed | A required router lookup in the `ErrorQueueDispatcher` factory broke the standalone options-builder path. The solution design's Components (Error Queue bypass facet) and Sends outside a Unit of Work (Error Queue forward) now look up `IRouteBrokeredMessages` optionally and fall back to `IForwardMessages` when the router is absent or lacks the facet; Verification strategy adds the absent-router case and keeps `MustResolveErrorQueueDispatcherWhenUseRouteToErrorQueueRecoveryActionComposedThroughTheParentBuild` unchanged. |
| R2-13 | 2 | review | medium | fixed | The record gave a false reason for skipping trust and credential review. Fixed by this record edit, as R2-02: the Round 1 line is corrected, and Round 2's tool pass is the independent review. |

## Decisions taken, listed for veto

- D1, context selection from a closed registry. Option taken: each reliability behaviour selects the one context the Relational Reliability Registry maps the command to through a selection facet `Chatter.MessageBrokers` publishes; the registry is closed, and `WithRelationalReliability` is mutually exclusive with the single-context entry points. Recommendation: strong. Touches: an ADR amendment, ADR-0006's "Clarifying amendment — the one-`DbContext` rule governs single-context mode". Recorded in ADR-0046.
- D2, ports forward to the open Unit of Work. Option taken: the non-generic `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` and `IRouteBrokeredMessages` forward to the Unit of Work open for the running command, read from a flow-static open-context stack; only `IUnitOfWork` keeps the one-registered-context shortcut, and `IUnitOfWork<TContext>` serves code outside handlers. Recommendation: strong. Touches: trust, because a handler reaches only its running command's database. Recorded in ADR-0047.
- D3, Delivery Entry per receive attempt and per context. Option taken: the Delivery Entry is kept per receive attempt and per context, each context's inbox must be its own table, refused at startup otherwise, and the same comparison covers `OutboxMessage`. Recommendation: strong. Touches: credentials, because the refusal names the data source and database and never the connection string. Recorded in ADR-0048.
- D4, Cross-Context Dispatch refused. Option taken: `Select` refuses an in-process dispatch, inside one context's open Unit of Work, of a command mapped to another context, whichever DI scope resolved the dispatcher. Recommendation: strong. Touches: none. Recorded in ADR-0045.
- D5, batch-id stamp and transaction-entry put-back. Option taken: the relational outbox stamps each row's `BatchId` with the id of the transaction its own context holds open, and `UnitOfWork<TContext>.ExecuteAsync` puts back the `IPersistanceTransaction` entry it overwrote; both reach single-context hosts as a fix. Recommendation: strong. Touches: none. Recorded in ADR-0047.
- D6, outbox first-attempt guard. Option taken: `OutboxProcessor.ProcessBatch` makes no attempt while its store reports an open transaction (#561), with the Single-context exception shipped in `Chatter.MessageBrokers`' 0.x minor release under `Changed`, migrating by enabling `WithOutboxPollingProcessor`. Recommendation: strong. Touches: scope, as a compatibility change for a single-context host that begins its own transaction and dispatches a command in it with the drain off. No ADR.
- D7, per-context drains and Retention Purges. Option taken: each registered context gets its own outbox drain target and, when configured with `WithRetention`, its own Retention Purge over its own options; each context's outbox must be its own table. Recommendation: strong. Touches: none. No ADR.
- D8, startup checks run before any receiver or drain starts. Option taken: every startup refusal runs in `IHostedLifecycleService.StartingAsync`, including the port facet check, which also verifies the resolved `IRouteBrokeredMessages` carries the Error Queue bypass facet, and `AddMessageBrokers` registers `IOutboxProcessor` only when none is registered. Recommendation: strong. Touches: scope, because the `IOutboxProcessor` registration change reaches single-context hosts and the PRD does not list it. No ADR.
- D9, each send path outside a Unit of Work decided on its own. Option taken: the Error Queue forward bypasses the outbox through the bypass facet, implemented by a new internal EF forwarding router in place of `OutboxBrokeredMessageRouter`; a host's own recovery action, a routing slip outside the reliability behaviours, an event handler's direct send and a top-level exempted command's send are refused, each with its supported route. Recommendation: strong. Touches: scope, because the event-handler route, the core bypass facet with its `ErrorQueueDispatcher` factory registration and the routing slip refusal are not in the PRD. No ADR; the send-port refusal is recorded in ADR-0047.
- D10, repeated multi-context registration merges. Option taken: a repeated `WithRelationalReliability` call merges into the one registry, each call staged per ADR-0032, with the registration refusals applied across calls and a refused call changing nothing. Recommendation: strong. Touches: none. No ADR.
- Shared-table comparison (Q1, R1-09). Option taken: when only one context's database or schema is unknown the pair is logged at Warning and not refused; two contexts on one data source that both leave the database unnamed, or both leave the schema unnamed, compare equal and are refused, naming the `Initial Catalog` or explicit-schema override. This departs from the comment's fix, which treated every unknown value as undetectable, so that ADR-0048's main case, two contexts on one SQL Server database with default table names, stays refused. Recommendation: strong. Touches: credentials, as in D3: the Warning and the refusal name the data source and database, never the connection string. Recorded in ADR-0048 and the solution design's Startup checks.
- Shared inbox and outbox table outcome (R2-01, R2-09). The round 2 comment lists this decision as D10, a number round 1 already gave to repeated multi-context registration. Option taken: compare data source, database, schema and table name, each part equal, different or indeterminate. A pair with any part different is allowed. Any other pair is refused at startup, and the refusal names the override, `Initial Catalog` or an explicit schema, when a part is unnamed or unknown. This entry replaces the Warning tail of the round 1 'Shared-table comparison (Q1, R1-09)' entry. Recommendation: strong; it fails closed, and the override covers a host that knows its tables differ. Touches: credentials, because the refusal names the data source and database and never the connection string; and an ADR amendment, ADR-0048 paragraph 2 and Consequences, amended on this branch. Recorded in ADR-0048 and the solution design's Startup checks and D3.
- Forwarding port check by resolved type (R2-03, R2-10). Option taken: the startup check covers every forwarding port, `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox`, `IRouteBrokeredMessages` and `IOutboxProcessor`, and refuses a service type whose resolved type is not the forwarding port the multi-context entry registered for it, rather than testing a marker facet; it is derived from what the entry registered, so it grows with the entry's forwarding ports. The forwarding router holds the forwarding outbox by its own type. Recommendation: strong. Touches: none. Recorded in the solution design's Startup checks, Failure modes and D8. No ADR.
- Keyed-aware `IOutboxProcessor` check kept in `Chatter.MessageBrokers` (R2-04, R2-11). Option taken: `AddMessageBrokers` registers `OutboxProcessor` as `IOutboxProcessor` only when no non-keyed `IOutboxProcessor` descriptor exists, tested with `IsKeyedService` first in `Chatter.MessageBrokers`, and the `AddIfNotRegistered` in `Chatter.CQRS` is unchanged, so its other callers keep the inherited keyed-descriptor gap. Recommendation: strong. Touches: scope, as D8, because the registration change reaches single-context hosts. Recorded in the solution design's Components, Existing-path coverage, Seam order step 1 and D8. No ADR.
- Login-dependent default schema for every provider other than SQLite (R2-01). Option taken: on SQL Server and on every other provider except SQLite, a null schema against a named one is indeterminate, because the default schema depends on the login; on SQLite a null schema stays comparable. Recommendation: strong; a provider whose default-schema rule the design does not list fails closed. Touches: none. Recorded in ADR-0048 paragraph 2 and the solution design's Startup checks and D3.
- `ChangeFeedReceiver` fix in Seam 3 (R2-08). Option taken: `ChangeFeedReceiver` replaces the delivery's `IMessageDispatcher` with the one from each attempt's own scope in Seam 3, with its `Chatter.SqlChangeFeed.Tests` fact and a `Chatter.SqlChangeFeed` CHANGELOG entry, so `Chatter.SqlChangeFeed`'s patch bump also carries a code fix; the `ScopedReceivedMessageDispatcher` fix ships in Seam 1. Recommendation: strong. Touches: scope, because the per-attempt dispatcher fix reaches single-context hosts and `Chatter.SqlChangeFeed`, and the PRD does not list it. Recorded in the solution design's Components, Existing-path coverage, Seam order step 3 and Versioning. No ADR.

## Decisions asked

None.

## Residuals

- Shared-table detection. Scope: the multi-context startup check's shared inbox and outbox table comparison. Ground: it reads the data source, database, schema and table name as each connection and model report them, without opening a connection. Bounded impact: a pair with any part different is allowed, and any other pair is refused at startup, including one with a part unknown on one side only, so contexts that rely on different login defaults, or that leave a database or schema unnamed on one side only, are refused until they set `Initial Catalog` or give the table an explicit schema. Two spellings of one database, such as a host alias and an IP address, are not detected, so such a host shares one table without being told. Recorded for the inbox in `docs/adr/0048-the-delivery-entry-is-kept-per-receive-attempt-and-per-context.md`, and for the outbox in the solution design's Startup checks and Failure modes, `docs/initiatives/multi-context-reliability/solution-design.md`.
