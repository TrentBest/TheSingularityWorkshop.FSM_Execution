<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# FSM_Execution Architecture

**Inspected baseline:** `development` at `cacc0de8b46fcccab287770d3895f3f58d5f5aeb`. The execution proof and Pages artifact workflows passed on this revision; Sith Policy failed because extra branch refs remain. See [Domain and Ownership](DOMAIN.md) for the authoritative scope/status vocabulary.

## Architecture at a glance

Execution is a host-neutral work-control boundary with two distinct state machines:

1. **Workflow run lifecycle** — accept, start, observe, cancel, and complete an explicit sequential workflow.
2. **Governed task lifecycle** — submit, claim under a fenced lease, investigate, implement, validate, make evidence-derived repair/review decisions, and hand off for human review.

The first executes registered handlers. The second governs a repository task and its authority/evidence. Do not implement a second workflow runner inside the task coordinator or collapse both lifecycles into a generic state enum.

## Component map

| Component | Responsibility | Persistence / authority |
|---|---|---|
| `WorkflowDefinition`, `WorkflowValidator` | Versioned data contract and complete preflight validation | In-memory definition; host handler registry |
| `WorkflowHandlerRegistry`, `WorkflowRunner` | Explicit operation routing and sequential execution | Host owns registered handlers; no dynamic code from definitions |
| `WorkflowExecutionContext` | Bounded per-run JSON inputs and write-once outputs | Per-run memory; 128 entries, 64 KiB/value, 1 MiB total |
| `WorkflowExecutionCoordinator` | Accept/start-once/snapshot/cancel/dispose lifecycle | In-memory snapshots; cooperative cancellation/timeout |
| `WorkTaskCoordinator` | Legal task transitions, claims, fencing leases, attempt limits, audit | Deterministic in-process state machine |
| `PersistentWorkTaskCoordinator` + JSONL stores | Restore and append task snapshots, repair attempts and incidents | Local-filesystem journals; not distributed storage |
| `WorkTaskCapabilityRegistry` | Short-lived task/lease/candidate/path/action grants | In-process authorization seam; not a sandbox |
| CODE RED contracts/stores | Incident state and signed receipt recovery | Host authenticates human/issues receipt; local durable incident/task audit |
| CiAi request mapping / dispatch marker / reconciler | Persist intent and bind a trusted marker to independently observed exact run/attempt | Host supplies GitHub observation and transport |
| CiAi notice receipt ledger | Idempotent durable notice-receipt state | Does not itself implement the authenticated HTTPS receiver or artifact pull |
| `HeadlessAiTurnBridge` + journal | Lease-gated provider invocation, provenance validation, at-most-once suppression | Local durable journal; provider credentials remain host-owned |
| `Execution.HeadlessAiHost` | Concrete source-pinned mapping to HeadlessAi request/executor | Build/fake-transport proof; live provider call unverified |
| FSM_API probe / Fox-Sheepdog | Deterministic FSM mechanics and cross-FSM demonstration | Real C# execution in CI; separate from workflow-run lifecycle |

## Workflow execution path

```mermaid
flowchart TD
  A[Host submits WorkflowDefinition] --> B[WorkflowValidator]
  B -->|Invalid| X[Invalid result; no handler invoked]
  B -->|Valid| C[WorkflowExecutionCoordinator accepts run]
  C --> D[Host starts run once]
  D --> E[WorkflowRunner]
  E --> F[Registered handler 1]
  F --> G[Registered handler N]
  G --> H[Structured WorkflowResult]
  H --> I[Immutable run snapshot]
  D --> J[Cooperative cancellation / timeout]
  J --> E
```

The definition is ordered and sequential. The coordinator retains snapshots only while it exists. A timeout requests cooperative cancellation; it is not hard termination. The task coordinator is not called by the workflow runner unless an explicit host composition connects them.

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
  L[Active CODE RED incident] --> M[Host-authenticated, signed recovery receipt]
  M --> N[Bounded CodeRed to Investigating recovery]
```

This is a conceptual summary of the implemented contracts, not a claim that every external GitHub/CiAi/ServerApp adapter is live. Repository mutation is separately capability-gated and requires a concrete trusted host adapter. A test fake is not production authorization.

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
| FSM_API | State-machine mechanics; Execution consumes actual APIs in its deterministic proof and does not reimplement them |
| FSM_COS | MicroBundle composition and RuntimeAssembly handoff; not a workflow runner |
| FSM_Serialization | Serialization primitives; no universal Execution manifest is implied |
| HeadlessAi | Model/provider execution; Execution retains task/lease/turn authority |
| CiAi | Workflow execution and evidence production/policy; Execution verifies exact evidence before task decisions |
| ServerApp / host | Authentication, credentials, listeners, GitHub adapters and concrete operations |
| GUI | Optional presentation and user intent; no authoritative lifecycle |
| StoryBuilder | Narrative canon and cross-repository visitor continuity; no engineering authority |

## Operational limits

- Workflow run state is in-memory; governed task/incident/attempt journals are local-filesystem persistence.
- JSONL coordination is not a distributed database or multi-host lock service.
- Capability grants are not a process/container sandbox.
- No arbitrary workflow scripts or self-authorizing definitions.
- Live GitHub dispatch, callback ingress, full CiAi evidence delivery, production human-authentication, real provider invocation, and end-to-end repair/handoff remain unverified on this development baseline.
- A Pages artifact is a validated static artifact, not a live deployment or authenticated host.
- No release, merge, publication, deployment, or branch deletion follows automatically from a successful test.

## Design rule

Prefer a small, explicit adapter over a second runtime. Keep workflow execution, governed task state, FSM mechanics, MicroBundle composition, host scheduling, provider invocation, evidence production, and presentation as distinct contracts until a source-backed integration test demonstrates the correct handoff.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
