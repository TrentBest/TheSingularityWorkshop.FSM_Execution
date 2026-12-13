<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# UML and Source Documentation Inventory

**Inventory date:** 2026-12-13  
**Branch:** development  
**Verified lifecycle source:** `c4794b987b7b22d0064b5cedfdeaeaa8858e84b7`  
**Exact-head proof:** [run #49144021648](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49144021648) — 147 tests, all project builds, separate-process FSM_API probe, repeatable Fox/Sheepdog evidence, artifact upload.

## Source inventory

The repository now has two distinct production FSM_API lifecycle adapters: one for accepted workflow runs and one for governed repository tasks. Execution retains work semantics, async execution, task leases, evidence decisions, and host authorization. The FSM_API probe and Fox/Sheepdog scenario remain separate deterministic demonstrations, not substitutes for either production lifecycle.

| Source area | Source files | Companion Markdown | Neighborhood UML | Status |
|---|---:|---|---|---|
| Workflow definition and runner | `WorkflowDefinition.cs`, `WorkflowRunner.cs`, `WorkflowValidator.cs` | [Workflow semantics](../WORKFLOW_SEMANTICS.md) | `WorkflowExecutionCoordinatorUML.md` | Implemented; tests pass |
| Workflow-run lifecycle | `WorkflowExecutionCoordinator.cs`, `FsmApiWorkflowLifecycle.cs` | `WorkflowExecutionCoordinator.md`, `FsmApiWorkflowLifecycle.md` | `FsmApiWorkflowLifecycleUML.md` | Implemented; FSM_API CurrentState authoritative |
| Governed-task lifecycle | `WorkTaskCoordinator.cs`, `FsmApiWorkTaskLifecycle.cs` | `FsmApiWorkTaskLifecycle.md`, `WORK_TASK_LIFECYCLE.md` | `FsmApiWorkTaskLifecycleUML.md` | Implemented; event replay reconstructs FSM_API handles |
| Durable task / incident / attempt journals | JSONL stores and persistent coordinators | `WORK_TASK_LIFECYCLE.md` | `FsmApiWorkTaskLifecycleUML.md` | Local single-host durability; not distributed |
| Task capability and evidence policy | Capability registry, repair decision policy, attempt journal | `WORK_TASK_LIFECYCLE.md` | `ExecutionUML.md` | Implemented as local contracts and deterministic policy |
| FSM_API CI probe | `Execution.FsmApiProbe/Program.cs` | `Program.md` | `ExecutionFsmApiProbeUML.md` | Implemented; separate-process proof passes |
| Fox/Sheepdog cross-FSM scenario | `Execution.FoxSheepdog/Program.cs` | `Program.md` | `ExecutionFoxSheepdogUML.md` | Implemented; deterministic trace/SVG passes |
| CiAi and HeadlessAi host boundaries | Workflow/ledger/bridge source areas | Domain-specific contract guides | Partial | Adapter contracts and local tests; live host integrations remain unverified |

## Current source-grounded views

- [Workflow coordinator neighborhood](WorkflowExecutionCoordinatorUML.md) — retained run lifecycle and sequential runner.
- [FSM_API workflow lifecycle](FsmApiWorkflowLifecycleUML.md) — actual run handle ownership, guarded edges, and transition sequence.
- [FSM_API governed-task lifecycle](FsmApiWorkTaskLifecycleUML.md) — per-task handle ownership, guarded edges, signed recovery, and replay.
- [FSM_API probe](ExecutionFsmApiProbeUML.md) and [Fox/Sheepdog scenario](ExecutionFoxSheepdogUML.md) — deterministic FSM mechanics and cross-FSM interaction.

## Remaining documentation gates

| Gate | Status | Evidence needed |
|---|---|---|
| Source-derived type inventory | Partial/manual | Stable symbol identity and source spans |
| Generated UML | Not implemented | Generator/Roslyn pipeline and pinned inputs |
| Stale-document / stale-diagram checks | Not implemented | CI validator that checks source identities and links |
| Complete public type companion coverage | Partial | Audit every significant public type |
| Browser/accessibility proof for Pages | Pending | Real browser keyboard, reduced-motion, responsive, and accessibility pass |

Manual source-grounded diagrams are not generated output. Conceptual architecture diagrams remain labelled as conceptual. Do not count an intended or pending integration as source-derived coverage.

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
