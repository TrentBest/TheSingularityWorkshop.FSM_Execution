<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# FSM_Execution Domain and Ownership

**Baseline:** `development` at `cacc0de8b46fcccab287770d3895f3f58d5f5aeb` (2026-12-05). The repository's latest observed execution proof and Pages artifact workflows passed on this revision; Sith Policy failed because additional branch refs remain. This document describes the checked-in development tree, not the union of open draft PRs.

## Domain definition

**FSM_Execution is the Workshop's host-neutral work-execution and governed-work lifecycle boundary.** It accepts explicit work, validates its contract before side effects, coordinates execution through host-registered capabilities, tracks task/run state and bounded authority, records auditable outcomes, and reconciles trusted external evidence before a lifecycle decision can advance.

Execution owns the *meaning and lifecycle of work*. It does not own the environment that supplies credentials, external transports, model providers, UI, composition, or publication authority.

The core invariant is:

> A request describes work; Execution validates and coordinates its lifecycle; a host supplies explicitly authorized capabilities; independently verified evidence determines evidence-gated transitions; a human retains approval authority for consequential actions.

## Domain model: two related but distinct lifecycles

Execution contains two different lifecycle models. They must not be collapsed into a single generic runner.

### 1. Explicit workflow execution

The workflow runtime is a host-neutral, in-process sequential executor.

- `WorkflowDefinition` is a data-only, schema-version-1 definition containing ordered steps and registered handler keys.
- `WorkflowValidator` validates the entire definition, including identity, version, step identity, and handler registration, before any handler is invoked.
- `WorkflowHandlerRegistry` is populated by the host. A workflow definition cannot grant itself capabilities.
- `WorkflowExecutionContext` exchanges bounded JSON data: at most 128 entries, 64 KiB per value, 1 MiB total, and JSON depth 32. Inputs are cloned immutable snapshots; outputs are write-once.
- `WorkflowRunner` executes registered handlers sequentially and returns structured step/workflow outcomes. Failure and cancellation stop later work; remaining steps are marked skipped. Exception details are reduced to safe type-level diagnostics.
- `WorkflowExecutionCoordinator` accepts a run, starts it once, exposes immutable snapshots, supports cancellation and optional cooperative timeout, and awaits cooperative work during asynchronous disposal.

This runtime is deliberately modest: it is not a parallel DAG scheduler, distributed queue, durable workflow engine, transaction manager, or process sandbox. Run snapshots are retained in memory for the coordinator lifetime. A handler that ignores cancellation can delay shutdown; a timeout requests cancellation and cannot forcibly terminate that handler.

### 2. Governed repository-work lifecycle

The governed-work model tracks a task across bounded investigation, implementation, validation, repair, and human-review handoff. It is not the sequential workflow runner.

- `WorkTaskRequest` binds a versioned task to a canonical repository, issue URL/number, full base commit SHA, explicit repository-relative allowed paths, correlation identity, and bounded attempt budget.
- `WorkTaskCoordinator` validates legal state transitions, claims, lease expiry, fencing-token identity, event ordering, attempt budgets, and evidence-gated decisions.
- Claims are time-bounded and fenced. Once a lease expires or is superseded, its former token cannot authorize later transitions.
- Task events are sequenced audit records. Evidence-derived transitions retain exact CI run/attempt identity and the evidence-payload digest.
- `PersistentWorkTaskCoordinator` restores snapshots from `JsonlWorkTaskStore` and persists mutations to an append-only local journal. If persistence fails after an in-memory mutation, the coordinator fails closed and requires restart/recovery from the durable journal.
- `WorkTaskRepairDecisionPolicy` evaluates contiguous, exact-provenance CI attempts against the task, repository, isolated branch, workflow path, candidate SHA, attempt ceiling, and elapsed-time budget. Incomplete, mismatched, duplicate, stale, or ambiguous evidence cannot produce a review-ready result.
- `WorkTaskCapabilityRegistry` issues opaque, short-lived, revocable grants bound to a live task lease, agent, repository, isolated branch, base/candidate SHA, allowed paths, and explicit action names. The registry is an authorization seam, not an OS/process sandbox.
- CODE RED incidents are separate durable records. Recovery requires a host-issued, signed, short-lived receipt bound to the active incident sequence and current task-event sequence. Execution verifies the configured receipt trust and records the consumed receipt with the recovery event; authentication of the human and receipt issuance remain host responsibilities.

The JSONL stores are local-filesystem durability primitives. Their append/replay and cooperating-writer behavior do not establish a distributed database, multi-host consensus, or safe semantics on arbitrary network filesystems.

## External evidence and provider boundaries

### CiAi dispatch and evidence

Execution persists a request/task mapping and dispatch intent before crossing the host/network boundary. A repeated intent is not silently dispatched again. A host adapter must independently observe the exact GitHub run and attempt, retrieve the trusted run marker from that run/attempt, and reconcile it against the immutable mapping. Zero or multiple matches remain non-actionable.

The development tree includes durable request-mapping/notice-receipt ledgers, exact-run marker parsing, dispatch-intent coordination, and deterministic reconciliation contracts. The documented `execution.ciai-artifact-ingress.v1` callback boundary describes metadata-only notice acceptance followed by immutable artifact retrieval.

**Not yet proven as a live end-to-end integration:** the authenticated HTTPS receiver and concrete production transport, complete CiAi producer publication/notice/receipt composition, live GitHub dispatch/reconciliation, remote callback delivery, and a full red → trusted evidence → bounded repair → green → human-reviewable handoff. Draft PRs may contain additional candidate work, but their code is not part of this development baseline until integrated and validated.

### HeadlessAi invocation

The Execution–HeadlessAi bridge is a lease-gated invocation boundary. It binds an invocation to task/candidate provenance, validates normalized result provenance, and uses a durable journal to suppress duplicate completed calls and stop automatic replay of indeterminate calls. The concrete `Execution.HeadlessAiHost` adapter maps to a pinned HeadlessAi contract; the manual console composition root is a host entry point.

Builds and fake-transport contract tests do not prove a live provider invocation. Host-managed credentials and a verified real provider call remain outstanding.

## Ownership boundaries

| Domain | Authority | Execution relationship |
|---|---|---|
| FSM_API | Finite-state-machine mechanics | Used by deterministic proof projects; Execution does not reimplement FSM primitives |
| FSM_COS | MicroBundle resolution/composition and `RuntimeAssembly` | Separate composition boundary; an assembly is not a workflow definition or result |
| FSM_Serialization | Serialization primitives/contracts | No universal Execution workflow format is claimed |
| HeadlessAi | Provider-neutral model request/execution | Execution owns task/lease/turn lifecycle and validates normalized provenance; host owns credentials |
| CiAi | CI workflow execution, evidence production, policy and provenance | Execution consumes only exact, independently verified evidence; CiAi does not grant repository capabilities |
| ServerApp / concrete host | Authentication, human identity, credentials, HTTP listeners, GitHub adapters and deployment environment | Supplies trusted adapters and host policy; these are not implied by core contracts |
| GUI | Human-facing presentation and explicit user intents | May display snapshots and send commands through a host adapter; it does not own authoritative state |
| StoryBuilder | Narrative canon, chronology, authored visitor journey and destination coordination | Frames the experience; it is not engineering evidence or an execution runtime |
| AnyApp / WebApp / WebPage / headless CI | Host environments | Adapt environment capabilities without duplicating the Execution lifecycle |

## Status vocabulary

Use these labels precisely in code, docs, Pages, and StoryBuilder handoffs:

- **Implemented in development:** source is present on the inspected `development` revision.
- **Tested:** a named automated test/workflow passed on the exact cited SHA.
- **Adapter contract:** an interface or wire contract exists; a live host implementation may still be absent.
- **Draft PR candidate:** implementation exists only on an unmerged PR branch and is not part of the development baseline.
- **Planned / unverified:** design intent without current executable proof.
- **Deployed:** only after an explicitly authorized deployment succeeds and the public destination is inspected.

A green deterministic test suite is evidence for the tested contract, not proof of live credentials, remote provider behavior, browser behavior, distributed durability, or publication readiness.

## Safety invariants

1. Validate the full definition/request before side effects.
2. Host registration and explicit capability grants determine what work may invoke.
3. Bind task, lease, repository, candidate SHA, path scope, and action at every consequential boundary.
4. Treat model output and CI diagnostics as data, never as authority.
5. Require independent exact-run evidence and bounded attempt/time budgets for repair decisions.
6. Treat ambiguous external outcomes as indeterminate and require reconciliation; never blindly replay a potentially completed side effect.
7. Keep human identity/authentication and approval issuance in the trusted host.
8. Keep merge, release, NuGet publication, Pages deployment, and branch deletion outside automatic execution authority.

## Next domain gates

1. Complete the current-source contract audit for task admission, lease/capability invalidation, exact-run evidence, artifact callback, and repository-operation boundaries.
2. Integrate FSM_API lifecycle mechanics only through a tested seam that preserves the existing WorkflowRunner and does not duplicate FSM_API.
3. Complete the authenticated CiAi evidence vertical slice with restart/fault-injection and exact-run provenance.
4. Complete host-owned human-approval and repository-operation composition without moving credentials or authorization into GUI/model output.
5. Prove one real provider invocation through host-managed credentials.
6. Add source-derived UML and stale-document checks so type, contract, tests, and diagrams remain aligned.
7. Validate the Pages experience in a browser and coordinate its visitor journey with StoryBuilder; artifact validation is not deployment.

## Related documents

- [README](../README.md) — product orientation and current proof.
- [Architecture](ARCHITECTURE.md) — component and host boundaries.
- [Workflow semantics](WORKFLOW_SEMANTICS.md) — sequential workflow contract.
- [Governed work task lifecycle](WORK_TASK_LIFECYCLE.md) — task states, leases, audit and evidence gates.
- [HeadlessAi turn bridge](HEADLESSAI_TURN_BRIDGE.md) — invocation, provenance and indeterminate-call rules.
- [CiAi artifact callback contract](CIAI_ARTIFACT_CALLBACK_CONTRACT.md) — notice/pull/receipt boundary.
- [Contract inspection ledger](CONTRACT_INSPECTION.md) — source-backed findings and unresolved questions.
- [Roadmap and readiness](ROADMAP.md) — verified milestones and next gates.
- [Pages experience](PAGES_EXPERIENCE.md) — visitor journey and publication boundary.
- [UML policy and inventory](UML/README.md) — diagram evidence and coverage.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
