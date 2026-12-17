<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Documentation Index

**Repository:** TheSingularityWorkshop.FSM_Execution  
**Purpose:** Navigate product theory, implementation evidence, diagrams, demonstrations, and readiness.

## Entry points

- [README](README.md) — product intent and current verified baseline.
- [Agent onboarding](AGENTS.md) — repository-specific contribution, safety, branch, release, and documentation rules.
- [Gallery](Gallery.md) — demonstrations and recipes.
- [Domain and ownership](docs/DOMAIN.md) — workflow/task lifecycle split, FSM_API state authority, neighbor ownership, safety invariants, and status vocabulary.
- [Execution theory](docs/EXECUTION_MODEL_THEORY.md) — model-neutral execution model, definitions, engines, schedulers, executors, hosts, instances, traces, authority, effects, and recovery.
- [Execution theory learning path](docs/THEORY/README.md) — twelve chapters with implementation boundaries and evidence-led progression.
- [Architecture](docs/ARCHITECTURE.md) — FSM_API-backed workflow-run and governed-task state, Execution-owned work semantics, and host boundaries.
- [Composed runtime handoff](docs/COMPOSED_RUNTIME_HANDOFF.md) — typed `RuntimeAssembly` composition boundary, upstream prerequisites, explicit non-goals, and execution safety acceptance gates.
- [Workflow semantics](docs/WORKFLOW_SEMANTICS.md) — version-1 execution model, FSM_API transition authority, bounded context, and limitations.
- [Host-facing workflow contract](src/Execution.Workflow/IWorkflowExecutionCoordinator.cs) — narrow submit/start/cancel/snapshot/disposal interface for Hub and headless hosts.
- [Autonomous development status projection](src/Execution.Workflow/AutonomousDevelopmentStatusProjection.cs) — validated, versioned, read-only task-status projection; includes lease, CI/evidence, approval, and host-action provenance without exposing receipts or commands.
- [Execution identity guard](scripts/verify-execution-identity.py) — checks source paths, C# namespaces, project references, and the canonical CI entry point; wired into runtime proof CI.
- [FSM_API lifecycle adapter companion](src/Execution.Workflow/FsmApiWorkflowLifecycle.md) — adapter contract, ownership, processing-group semantics, cleanup, and tests.
- [FSM_API workflow lifecycle UML](docs/UML/FsmApiWorkflowLifecycleUML.md) — type neighborhood, guarded edges, and transition sequence.
- [FSM_API governed-task lifecycle companion](src/Execution.Workflow/FsmApiWorkTaskLifecycle.md) — per-task state authority, transition guards, durable replay, and signed recovery.
- [FSM_API governed-task lifecycle UML](docs/UML/FsmApiWorkTaskLifecycleUML.md) — source-grounded type neighborhood, task states, and restore sequence.
- [Workflow execution context](docs/WORKFLOW_EXECUTION_CONTEXT.md) — typed JSON inputs/outputs, enforced size limits, host ownership, and data-only safety boundary.
- [Governed work task lifecycle](docs/WORK_TASK_LIFECYCLE.md) — task envelopes, fenced leases, local journals, capabilities, CODE RED notices, and exact-CI repair decisions.
- [CiAi artifact callback contract](docs/CIAI_ARTIFACT_CALLBACK_CONTRACT.md) — metadata notice, immutable artifact retrieval, durable receipt boundary, and outstanding host transport.
- [Execution–HeadlessAi turn bridge](docs/HEADLESSAI_TURN_BRIDGE.md) — task-lease-gated invocation, durable at-most-once journal, host adapter mapping, and remaining live-integration gates.
- [Concrete HeadlessAi host adapter](docs/HEADLESSAI_HOST_ADAPTER.md) — pinned source integration, immutable request mapping, normalized result mapping, credential boundaries, and manual provider smoke runner.
- [Contract inspection ledger](docs/CONTRACT_INSPECTION.md) — source-backed findings and unresolved decisions.
- [Pages experience contract](docs/PAGES_EXPERIENCE.md) — Control Deck visitor journey, evidence grammar, accessibility, StoryBuilder ownership, and publication gate.
- [Roadmap and readiness](docs/ROADMAP.md) — exact verification and next gates.
- [Hermit creative-production lifecycle integration](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/62) — source-backed integration audit; keeps Hermit's authoring/publication workflow distinct from Execution's lifecycle and authority boundary.
- [UML policy and inventory](docs/UML/README.md) — diagrams, source provenance, and coverage.

## Coverage ledger

| Area | Current status | Evidence / next action |
|---|---|---|
| Domain ownership | Model-neutral theory and twelve-chapter learning path now accompany the source-grounded domain document | [Execution Theory](docs/EXECUTION_MODEL_THEORY.md), [learning path](docs/THEORY/README.md), and [Domain](docs/DOMAIN.md); keep implementation, adapter, and roadmap claims distinct |
| Sequential workflow definition | Implemented, validated, and tested | [Definition](src/Execution.Workflow/WorkflowDefinition.cs), [validator](src/Execution.Workflow/WorkflowValidator.cs), [runner](src/Execution.Workflow/WorkflowRunner.cs) |
| FSM_API production workflow lifecycle | Implemented and tested; exact-head proof passed | [Adapter](src/Execution.Workflow/FsmApiWorkflowLifecycle.cs), [tests](tests/Execution.Workflow.Tests/FsmApiWorkflowLifecycleTests.cs), [exact-head proof #49477060826](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49477060826) |
| FSM_API task lifecycle | Implemented and tested | [Adapter](src/Execution.Workflow/FsmApiWorkTaskLifecycle.cs), [companion](src/Execution.Workflow/FsmApiWorkTaskLifecycle.md), [tests](tests/Execution.Workflow.Tests/WorkTaskCoordinatorTests.cs), and [exact-head proof #49477060826](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49477060826) |
| Governed work lifecycle | Implemented with FSM_API-backed state and Execution-owned policy | [Task lifecycle](docs/WORK_TASK_LIFECYCLE.md); JSONL replay reconstructs handles; local journals are single-host durability, not distributed storage |
| Task capability/evidence gates | Implemented as local contracts and deterministic policy | Exact candidate/run/attempt provenance, bounded attempts/time, scoped grants; live repository adapter remains |
| HeadlessAi turn bridge and host adapter | Implemented and tested with pinned source | [Turn bridge](docs/HEADLESSAI_TURN_BRIDGE.md), [host adapter](docs/HEADLESSAI_HOST_ADAPTER.md); real provider invocation unverified |
| CiAi artifact ingress | Wire contract and partial local ledger support | [Callback contract](docs/CIAI_ARTIFACT_CALLBACK_CONTRACT.md); authenticated receiver, immutable pull, and producer delivery remain |
| CI execution | Latest development proof passed on `1ce0f902fa1179c0d07160d89a77b915edf714e4`; latest PR #63 candidate also passed exact-head runtime and Pages validation | [development runtime #49477060826](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49477060826); PR #63 candidate `bc5d4f0` passed [runtime #867](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49936304215) and [Pages #104](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49936305608); [Sith Policy #49936299585](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49936299585) remains blocked by 20 refs (18 additional beyond the canonical pair); Pages deployment skipped |
| Pages artifact | Exact-head candidate artifact validated; deployment remains skipped | [#49491787498](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49491787498) passed navigation, fixed-stage experience, JavaScript syntax, artifact assembly, and CiAi repository/progress contracts on `cd95840594a3269c4ce17b0bb9dbc9073ed6b90b`; artifact [16854944440](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49491787498/artifacts/16854944440), SHA-256 `0a2eed9bfed2bacea838e764f68bdeb4b8d543977072478a17847d2595df2db2`; deploy skipped; browser acceptance/publication remain separate |
| Source-derived UML | Manual views and companion docs now cover both FSM_API lifecycle adapters | [UML inventory](docs/UML/README.md); automated generation/stale-view checks remain |
| Hermit creative-production lifecycle | Not yet integrated with FSM_Execution | [Issue #62](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/62); audit existing workflow/task contracts before proposing new interfaces |
| Release/publication | Not in scope | Requires explicit owner approval |

## Update rule

Every claimed capability must point to implementation, tests, a workflow run, or a reproducible artifact. Keep proposed architecture separate from implemented behavior. Update this ledger when evidence changes.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
