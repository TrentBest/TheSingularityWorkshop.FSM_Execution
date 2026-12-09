<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Documentation Index

**Repository:** TheSingularityWorkshop.FSM_Execution  
**Purpose:** Navigate product theory, implementation evidence, diagrams, demonstrations, and readiness.

## Entry points

- [README](README.md) — product intent and current verified baseline.
- [Agent onboarding](AGENTS.md) — repository-specific contribution, safety, branch, release, and documentation rules.
- [Gallery](Gallery.md) — demonstrations and recipes.
- [Domain and ownership](docs/DOMAIN.md) — workflow/task lifecycle split, neighbor ownership, safety invariants, and status vocabulary.
- [Architecture](docs/ARCHITECTURE.md) — FSM_API-backed workflow run state, Execution-owned task lifecycle, host boundaries, and the composed-runtime execution gap.
- [Composed runtime handoff](docs/COMPOSED_RUNTIME_HANDOFF.md) — source-backed MicroBundleDomain/FSM_COS/FSM_Execution contract map and future adapter gates.
- [Workflow semantics](docs/WORKFLOW_SEMANTICS.md) — version-1 execution model, FSM_API transition authority, bounded context, and limitations.
- [FSM_API lifecycle adapter companion](src/Execution.Workflow/FsmApiWorkflowLifecycle.md) — adapter contract, ownership, processing-group semantics, cleanup, and tests.
- [FSM_API lifecycle UML](docs/UML/FsmApiWorkflowLifecycleUML.md) — type neighborhood, guarded edges, and transition sequence.
- [Workflow execution context](docs/WORKFLOW_EXECUTION_CONTEXT.md) — typed JSON inputs/outputs, enforced size limits, host ownership, and data-only safety boundary.
- [Governed work task lifecycle](docs/WORK_TASK_LIFECYCLE.md) — task envelopes, fenced leases, local journals, capabilities, CODE RED notices, and exact-CI repair decisions.
- [CiAi artifact callback contract](docs/CIAI_ARTIFACT_CALLBACK_CONTRACT.md) — metadata notice, immutable artifact retrieval, durable receipt boundary, and outstanding host transport.
- [Execution–HeadlessAi turn bridge](docs/HEADLESSAI_TURN_BRIDGE.md) — task-lease-gated invocation, durable at-most-once journal, host adapter mapping, and remaining live-integration gates.
- [Concrete HeadlessAi host adapter](docs/HEADLESSAI_HOST_ADAPTER.md) — pinned source integration, immutable request mapping, normalized result mapping, credential boundaries, and manual provider smoke runner.
- [Contract inspection ledger](docs/CONTRACT_INSPECTION.md) — source-backed findings and unresolved decisions.
- [Roadmap and readiness](docs/ROADMAP.md) — exact verification and next gates.
- [UML policy and inventory](docs/UML/README.md) — diagrams, source provenance, and coverage.

## Coverage ledger

| Area | Current status | Evidence / next action |
|---|---|---|
| Domain ownership | Documented against the current source baseline | [Domain](docs/DOMAIN.md); keep implementation, adapter, and roadmap claims distinct |
| Sequential workflow definition | Implemented, validated, and tested | [Definition](src/Execution.Workflow/WorkflowDefinition.cs), [validator](src/Execution.Workflow/WorkflowValidator.cs), [runner](src/Execution.Workflow/WorkflowRunner.cs) |
| FSM_API production workflow lifecycle | Implemented and tested; exact-head proof passed | [Adapter](src/Execution.Workflow/FsmApiWorkflowLifecycle.cs), [tests](tests/Execution.Workflow.Tests/FsmApiWorkflowLifecycleTests.cs), [run #47959644925](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/47959644925) |
| FSM_API task lifecycle | Not yet integrated | Draft PR #32 proposes FSM_API-backed task-state replay; port against current namespace and preserve signed CODE RED receipt compatibility |
| Governed work lifecycle | Implemented with Execution-owned transitions | [Task lifecycle](docs/WORK_TASK_LIFECYCLE.md); local journals are single-host durability, not distributed storage |
| Task capability/evidence gates | Implemented as local contracts and deterministic policy | Exact candidate/run/attempt provenance, bounded attempts/time, scoped grants; live repository adapter remains |
| HeadlessAi turn bridge and host adapter | Implemented and tested with pinned source | [Turn bridge](docs/HEADLESSAI_TURN_BRIDGE.md), [host adapter](docs/HEADLESSAI_HOST_ADAPTER.md); real provider invocation unverified |
| CiAi artifact ingress | Wire contract and partial local ledger support | [Callback contract](docs/CIAI_ARTIFACT_CALLBACK_CONTRACT.md); authenticated receiver, immutable pull, and producer delivery remain |
| CI execution | Exact-head proof #567 passed workflow tests, project builds, separate-process FSM_API probe, Fox/Sheepdog scenario, and evidence upload at `0382bcc45dfa5469f6478b7f64f4cf3aa2ac84c9` | [Proof #567](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48007046024); Sith Policy remains failed on extra branches [#1376](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48250043905) |
| Pages artifact | Fixed-stage workbench plus silent five-beat Control Deck arrival passed artifact and CiAi contract validation on a prior site revision | [Pages run #30](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48006711940); artifact uploaded, deploy job skipped; current-source rebuild, browser validation, and deployment remain separate |
| Source-derived UML | Manual views and companion docs, now including the FSM_API lifecycle adapter | [UML inventory](docs/UML/README.md); automated generation/stale-view checks remain |
| Release/publication | Not in scope | Requires explicit owner approval |

## Update rule

Every claimed capability must point to implementation, tests, a workflow run, or a reproducible artifact. Keep proposed architecture separate from implemented behavior. Update this ledger when evidence changes.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
