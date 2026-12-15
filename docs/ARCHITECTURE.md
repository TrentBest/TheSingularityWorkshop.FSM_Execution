<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>
> **Latest exact-head runtime proof:** source `fb528ce6700180105d905cfa852c1d62235ec8a1`; [runtime proof #852](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49472089819) passed workflow tests, project builds, the separate-process FSM_API probe, deterministic Fox/Sheepdog execution twice, and evidence-artifact upload. This is the latest verified source/docs head at this checkpoint; earlier proof #793 remains historical evidence for its own source SHA. FSM_API remains pinned to `7ddfd3d078d6546fe394020975c4a6bf6a5c80b3`. **Pages artifact:** source `40c7207f037e63cdab78ccb13736b1dcd3344a58`; [Pages validation #91](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49471512014) passed site and CiAi contract validation; artifact `16848355204` uploaded and deployment was skipped. This is not a public deployment. The 2026-12-15 live branch census found 19 refs (only `development` and `master` are canonical). Eleven PRs have been closed after incorporation or supersession; eight branches remain ready for owner deletion. Four older lifecycle branches have disappeared from the live inventory. No branch was deleted by this agent. Sith Policy remains non-compliant until only `development` and `master` remain; the current live branch API reports 19 refs. Eleven PRs have been closed after incorporation or supersession, four older lifecycle branches have disappeared, and eight branches remain ready for owner deletion. No branch was deleted by this agent.

# FSM_Execution Architecture

See [Domain and Ownership](DOMAIN.md) for the current inspected implementation baseline, exact-head proof, and authoritative scope/status vocabulary.

## Architecture at a glance

Execution is a host-neutral work-control boundary with two distinct lifecycles:

1. **Workflow run lifecycle:** FSM_API owns the operational state of each accepted workflow run; Execution owns the asynchronous sequential work and host-facing lifecycle.
2. **Governed task lifecycle:** FSM_API owns each task's operational state through a dedicated handle; Execution owns task semantics, fenced leases, audit, evidence-gated repair decisions, and human-review handoff.

The first executes registered handlers. The second governs a repository task and its authority/evidence. Do not implement a second workflow runner inside the task coordinator or collapse both lifecycles into a generic state enum.

## Component map

| Component | Responsibility | Persistence / authority |
|---|---|---|
| `WorkflowDefinition`, `WorkflowValidator` | Versioned data contract and complete preflight validation | In-memory definition; host handler registry |
| `WorkflowHandlerRegistry`, `WorkflowRunner` | Explicit operation routing and sequential execution | Host owns registered handlers; no dynamic code from definitions |
| `WorkflowExecutionContext` | Bounded per-run JSON inputs and write-once outputs | Per-run memory; 128 entries, 64 KiB/value, 1 MiB total |
| `WorkflowExecutionCoordinator` | Accept/start-once/snapshot/cancel/dispose lifecycle | Run status read from FSM_API; timestamps/results retained in coordinator memory |
| `FsmApiWorkflowLifecycle` | One unique definition/group per coordinator; one handle/context per run; guarded lifecycle transitions | FSM_API owns CurrentState; explicit update on commands; handles/definition destroyed on disposal |
| `WorkTaskCoordinator` + `FsmApiWorkTaskLifecycle` | Task state transitions, claims, fencing leases, attempt limits, audit | FSM_API `CurrentState` is authoritative; Execution owns policy and metadata |
| `PersistentWorkTaskCoordinator` + JSONL stores | Replay task event history into FSM_API handles; append task snapshots, repair attempts and incidents | Local-filesystem journals; not distributed storage |
| `WorkTaskCapabilityRegistry` | Short-lived task/lease/candidate/path/action grants | In-process authorization seam; not a sandbox |
| CODE RED contracts/stores | Incident state and signed receipt recovery | Host authenticates human/issues receipt; local durable incident/task audit |
| CiAi request mapping / dispatch marker / reconciler | Persist intent and bind a trusted marker to independently observed exact run/attempt | Host supplies GitHub observation and transport |
| CiAi notice receipt ledger | Idempotent durable notice-receipt state | Does not itself implement the authenticated HTTPS receiver or artifact pull |
| `HeadlessAiTurnBridge` + journal | Lease-gated provider invocation, provenance validation, at-most-once suppression | Local durable journal; provider credentials remain host-owned |
| `Execution.HeadlessAiHost` | Concrete source-pinned mapping to HeadlessAi request/executor | Build/fake-transport proof; live provider call unverified |
| FSM_API probe / Fox-Sheepdog | Deterministic FSM mechanics and cross-FSM demonstration | Real C# execution in CI; separate from workflow/task lifecycle |

## Workflow run lifecycle

`FsmApiWorkflowLifecycle` creates one uniquely named FSM_API definition and processing group for each `WorkflowExecutionCoordinator`. Each accepted run receives a separate `FSMHandle` and caller-owned `IStateContext`. The coordinator does not store a mutable duplicate status field; snapshots read `FSMHandle.CurrentState`.

The definition has these guarded edges:

- `Accepted → Running` and `Accepted → Cancelled`.
- `Running → Succeeded | Failed | Cancelled | TimedOut | Invalid`.

Execution sets a request value in the run context and explicitly calls `FsmApi.Interaction.Update(processingGroup)`. The guard for that exact run authorizes the requested edge; all other handles in the same group remain unchanged. The FSM is configured with process rate `-1`, meaning each explicit update call evaluates the group; there is no background scheduler or wall-clock tick.

```mermaid
sequenceDiagram
  participant Host
  participant Coordinator as WorkflowExecutionCoordinator
  participant Lifecycle as FsmApiWorkflowLifecycle
  participant FSM as FSM_API
  participant Runner as WorkflowRunner

  Host->>Coordinator: Submit(definition, context)
  Coordinator->>Lifecycle: CreateRun(runId)
  Lifecycle->>FSM: Create handle in Accepted
  Coordinator-->>Host: Accepted snapshot (CurrentState)
  Host->>Coordinator: StartAsync(runId)
  Coordinator->>Lifecycle: Transition(Running)
  Lifecycle->>FSM: Update(unique processing group)
  Coordinator->>Runner: RunWithContextAsync
  Runner-->>Coordinator: WorkflowResult
  Coordinator->>Lifecycle: Transition(terminal status)
  Lifecycle->>FSM: Update(unique processing group)
  Host->>Coordinator: GetSnapshot(runId)
  Coordinator->>FSM: Read CurrentState
  Coordinator-->>Host: Immutable snapshot + result
```

`WorkflowRunner` remains the only sequential async step executor. FSM_API is not a replacement runner or parallel scheduler. The adapter serializes its own FSM_API operations with a static gate; unrelated consumers of the same process-global FSM_API registry must coordinate at their host boundary.

## Governed task path

```mermaid
flowchart TD
  A[Validated WorkTaskRequest] --> B[Queued task]
  B --> C[Claim with expiring lease and fencing token]
  C --> D[Investigating]
  D --> E[Implementing]
  E --> F[Validating]
  F --> G[Exact CI evidence + attempt history]
  G -->|Complete success| H[ReviewReady]
  G -->|Actionable failure within budget| I[RepairRequired]
  G -->|Mismatch, incomplete, exhausted, ambiguous| J[Blocked / CodeRed]
  I --> D
  H --> K[Human review / handoff]
  L[Active CODE RED incident] --> M[Host-issued signed recovery receipt]
  M --> N[Bounded CodeRed to Investigating recovery]
```

The graph above is evaluated by FSM_API through `FsmApiWorkTaskLifecycle`; `WorkTaskCoordinator` does not maintain a duplicate mutable status or a second transition table. Execution still decides whether an evidence-gated transition may be requested. The `CodeRed` → `Investigating` edge is guarded by a host-approved signed receipt, and journal restore re-verifies the receipt against the current host trust configuration. An expired CODE RED lease cannot be reclaimed; `ReviewReady` is reserved for handoff or stop.

## Evidence and provider boundaries

- A dispatch intent is persisted before the dispatcher is called. A duplicate intent requests reconciliation; it is not sent again automatically.
- The request mapping binds repository/task/candidate/workflow provenance and expected expiry. The exact-run marker must be retrieved from the independently identified GitHub run/attempt.
- Reconciliation accepts one unique match. No match, multiple matches, conflicting bindings, cancelled requests, and expired requests remain non-actionable.
- Repair policy accepts contiguous attempt history and exact evidence provenance. Diagnostic test reports cannot replace authoritative workflow evidence.
- HeadlessAi results are normalized and rebound to the immutable request fingerprint and task/candidate identity. An indeterminate provider call is not automatically replayed.
- Host adapters own GitHub credentials, provider credentials, authenticated identity, network transport, and remote side effects.

## Workshop ownership

| Neighbor | Boundary |
|---|---|
| FSM_API | Authoritative finite-state mechanics for workflow-run and governed-task lifecycles; Execution retains work semantics and authorization |
| FSM_COS | MicroBundle composition and RuntimeAssembly handoff; not a workflow runner |
| FSM_Serialization | Serialization primitives; no universal Execution manifest is implied |
| HeadlessAi | Model/provider execution; Execution retains task/lease/turn authority |
| CiAi | Workflow execution and evidence production/policy; Execution verifies exact evidence before task decisions |
| ServerApp / host | Authentication, credentials, listeners, GitHub adapters and concrete operations |
| GUI | Optional presentation and user intent; no authoritative lifecycle |
| StoryBuilder | Narrative canon and cross-repository visitor continuity; no engineering authority |

## Operational limits

- Workflow run state and handles are in-memory; governed task/incident/attempt journals are local-filesystem persistence.
- JSONL coordination is not a distributed database or multi-host lock service.
- Capability grants are not a process/container sandbox.
- No arbitrary workflow scripts or self-authorizing definitions.
- Live GitHub dispatch, callback ingress, full CiAi evidence delivery, production human-authentication, real provider invocation, and end-to-end repair/handoff remain unverified on this development baseline.
- FSM_API task handles are in-process; JSONL replay is local-filesystem durability, not distributed state or cross-process lease arbitration.
- A Pages artifact is a validated static artifact, not a live deployment or authenticated host.
- No release, merge, publication, deployment, or branch deletion follows automatically from a successful test.

## Design rule

Prefer a small, explicit adapter over a second runtime. Keep workflow execution, governed task state, FSM mechanics, MicroBundle composition, host scheduling, provider invocation, evidence production, and presentation as distinct contracts until a source-backed integration test demonstrates the correct handoff.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
