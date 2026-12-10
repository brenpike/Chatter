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
rounds: 1
clean_round: false
---

# Design review record: Multi-context relational reliability

This is the initiative's first design review record. The stamps are the blobs at `59794294c3144300461b6de2d7b8188b785b32ce`, the commit round 1 reviewed, read with `git ls-tree --full-tree <commit> -- <path>`. A record with `verdict` `fail` keeps its stamps; only the record that sets `verdict` `pass` re-stamps, to the commit its clean pass reviewed.

## Reviewed documents

Round 1 reviewed commit `59794294c3144300461b6de2d7b8188b785b32ce`. The stamped documents are:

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
- No local review tool pass ran: the design touches no trust boundary, credentials or merge path.

The round was not clean: 15 new findings (2 high, 4 medium and 9 low), all fixed in this fix run.

Diminishing-returns check: no signal fired (first round).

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

## Decisions asked

None.

## Residuals

- Shared-table detection (ADR-0048). Scope: the multi-context startup check's shared inbox and outbox table comparison. Ground: it reads the data source, database and schema as each connection and model report them, without opening a connection. Bounded impact: two spellings of one database, such as a host alias and an IP address, are not detected, so such a host shares one table without being told; contexts that rely on different login defaults are refused until they name their database or schema. Recorded in `docs/adr/0048-the-delivery-entry-is-kept-per-receive-attempt-and-per-context.md`.
