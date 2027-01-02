<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# TheSingularityWorkshop.FSM_Execution

[![CI](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/workflows/execution-fsm-api-probe.yml/badge.svg?branch=development)](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/workflows/execution-fsm-api-probe.yml)
[![License: MIT](https://img.shields.io/github/license/TrentBest/TheSingularityWorkshop.FSM_Execution)](LICENSE)
[![Sith Policy](assets/sith-policy.svg)](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/workflows/sith-policy.yml)
[![Pages artifact](https://img.shields.io/github/actions/workflow/status/TrentBest/TheSingularityWorkshop.FSM_Execution/pages.yml?branch=development&style=flat-square&logo=githubactions&label=Pages%20artifact)](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/workflows/pages.yml)

**FSM_Execution is the Workshop's host-neutral work-execution and governed-work lifecycle boundary.** It validates explicit work before side effects, coordinates execution through host-registered capabilities, tracks lifecycle and authority, and requires independently verified evidence for evidence-gated decisions. GUI may present state when a host chooses to appear; GUI is not the executor.

> **Latest completed runtime proof:** exact-head source `cb653f3c1779a3d3c85345ef5f54802fc94edaa0`; [runtime workflow #53266953917](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/53266953917) passed all substantive stages: .NET 10 restore, workflow-runtime and pinned CiAi V1 consumer-boundary tests (**228 passed, 0 failed, 0 skipped**), all project builds, the separate-process FSM_API probe, repeated Fox/Sheepdog execution, and evidence-artifact publication. The suite now includes verified CiAi artifact pull/staging boundary tests: approved same-origin redirect, rejection of unapproved redirect and mismatched transport response URI, exact size/SHA-256 validation, media-type enforcement, expiry and request-registration binding, and durable content-addressed staging. This is a library boundary with a host-supplied transport contract; it does not prove a production HTTP adapter, DNS/IP enforcement implementation, authenticated provider retrieval, provider acknowledgement, or end-to-end ADP execution. The existing durable V1 packet acceptance and crash-recovery proofs remain intact. CiAi's producer-owned `CiWorkflowEvidencePacket` remains pinned at `0682429918406a67e577e647b4eaed39c41a8042`; no parser fork or NuGet publication was introduced. **Pages publication:** [Pages run #117](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/50571220430) deployed the validated artifact to [the public Execution Workbench](https://trentbest.github.io/TheSingularityWorkshop.FSM_Execution/); no site asset changed after that deployment, so runtime/documentation-only updates do not require a redundant publication. **Sith Policy:** [run #53266953903](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/53266953903) failed closed because the live inventory remains 20 branches (the required `development` + `master` pair plus 18 extras). Policy evidence refreshes were written only to `development`; `master` was not changed. No branch was deleted, and NuGet/release behavior remains untouched.

Workflow meaning should not be buried in a desktop window, browser component, or CI YAML. Execution provides a small, inspectable boundary that hosts can use without depending on GUI or a particular platform. Workflow definitions are data; hosts explicitly register the capabilities that definitions may invoke.

## 02 — Ownership boundaries

- **Execution executes:** validates workflows; accepts and starts runs; coordinates lifecycle and cancellation; governs repository tasks, leases, capabilities, evidence decisions, and structured outcomes.
- **FSM_API supplies the heartbeat:** the production `WorkflowExecutionCoordinator` and `WorkTaskCoordinator` use actual FSM_API definitions, per-run/per-task handles, guarded transitions, and processing groups. Each handle's `CurrentState` is authoritative; Execution does not maintain a duplicate mutable status field.
- **The / Architect owns the Hub experience:** decides what work to request and when the Hub should present itself.
- **GUI presents:** renders the Hub workbench and maps explicit user intents to supported commands. It does not own execution state or the authoritative loop.
- **FSM_COS composes:** resolves MicroBundles and returns a `RuntimeAssembly`. Composition is not workflow execution.
- **Hosts provide capabilities:** AnyApp (WPF), WebApp (web), The (workshop/Hub surface), WebPage, and headless/CI hosts adapt their environment and register permitted handlers. Listing a host describes an ownership boundary, not proof that its adapter is implemented.
- **HeadlessAi executes model requests; CiAi produces CI evidence and policy; ServerApp owns concrete host authentication, credentials, listeners, and external operations.**
- **StoryBuilder owns narrative canon and visitor continuity**, not Execution's technical truth or runtime.

Execution deliberately keeps workflow steps, WebPage process-group ticks, FSM_API lifecycle mechanics, and FSM_COS `RuntimeAssembly` as distinct contracts. FSM_API owns both workflow-run and governed-task state mechanics; Execution retains task semantics, leases, attempts, evidence policy, and host authorization. Durable JSONL replay reconstructs FSM_API task handles from the validated event history.

## 03 — See it in a minute

Start with the [version-1 workflow definition](src/Execution.Workflow/WorkflowDefinition.cs), [sequential runner](src/Execution.Workflow/WorkflowRunner.cs), [retained execution coordinator](src/Execution.Workflow/WorkflowExecutionCoordinator.cs), [workflow lifecycle adapter](src/Execution.Workflow/FsmApiWorkflowLifecycle.cs), and [governed-task lifecycle adapter](src/Execution.Workflow/FsmApiWorkTaskLifecycle.cs).

A host can:
1. Register allowed operations in `WorkflowHandlerRegistry`.
2. Submit a typed workflow definition and receive an `Accepted` run snapshot.
3. Start that run once; FSM_API owns its operational state transitions.
4. Observe immutable snapshots through `GetSnapshot`.
5. Request cooperative cancellation through `Cancel`.
6. Read the terminal `WorkflowResult` and per-step outcomes; an optional timeout reports `TimedOut` separately from caller-requested `Cancelled`.

The first version executes named handlers sequentially. It validates the complete definition before invoking any handler, stops after failure, and records remaining steps as skipped. Cancellation and timeout are cooperative: a handler that ignores its token cannot be forcibly stopped. Workflow run snapshots and FSM_API handles are retained in memory only.

The separate [FSM_API probe](src/Execution.FsmApiProbe/Program.cs) and [Fox/Sheepdog scenario](src/Execution.FoxSheepdog/Program.cs) remain deterministic state-execution demonstrations. They exercise real FSM_API behavior and generate reproducible evidence; they are not automatically treated as Hub workflows.

## 04 — Governed work, evidence, and providers

- [Domain and ownership](docs/DOMAIN.md) — full Execution responsibility and explicit neighbor boundaries.
- [Execution theory](docs/EXECUTION_MODEL_THEORY.md) — model-neutral execution domain, vocabulary, authority, engines, hosts, evidence, and recovery.
- [Autonomous development status projection](src/Execution.Workflow/AutonomousDevelopmentStatusProjection.cs) — versioned read-only view of validated task snapshots, leases, CI/evidence, and approval provenance.
- [Theory learning path](docs/THEORY/README.md) — twelve chapters on workflow, leases, capabilities, scheduling, concurrency, async, and parallelism.
- [Architecture](docs/ARCHITECTURE.md) — component ownership and both lifecycle models.
- [Workflow semantics](docs/WORKFLOW_SEMANTICS.md) — sequential runner, FSM_API-backed run state, cancellation, timeout, and context.
- [FSM_API workflow lifecycle companion](src/Execution.Workflow/FsmApiWorkflowLifecycle.md) and [UML neighborhood](docs/UML/FsmApiWorkflowLifecycleUML.md).
- [FSM_API governed-task lifecycle companion](src/Execution.Workflow/FsmApiWorkTaskLifecycle.md) and [UML neighborhood](docs/UML/FsmApiWorkTaskLifecycleUML.md).
- [Governed work task lifecycle](docs/WORK_TASK_LIFECYCLE.md) — task envelopes, fenced leases, local journals, capabilities, CODE RED recovery, and exact-CI repair decisions.
- [CiAi artifact callback contract](docs/CIAI_ARTIFACT_CALLBACK_CONTRACT.md) — notice/pull/receipt boundary; [verified retrieval/staging component](src/Execution.Workflow/CiAiArtifactRetrievalService.cs) and [regression tests](tests/Execution.Workflow.Tests/CiAiArtifactRetrievalServiceTests.cs); production host transport, DNS/IP enforcement, and live provider integration remain outstanding.
- [Execution–HeadlessAi turn bridge](docs/HEADLESSAI_TURN_BRIDGE.md) — lease-gated invocation, durable at-most-once journal, and provenance checks.
- [Concrete HeadlessAi host adapter](docs/HEADLESSAI_HOST_ADAPTER.md) — pinned source integration, request/result mapping, credential boundaries, and manual provider runner.
- [Roadmap and readiness](docs/ROADMAP.md) — exact verification and remaining integration gates.
- [Documentation index](DOCUMENTATION_INDEX.md) — entry points and coverage.
- [UML documentation](docs/UML/README.md) — source-grounded diagrams and coverage policy.
- [Agent onboarding](AGENTS.md) — ownership, branch/release guardrails, safety, and evidence rules.

## 05 — Limits and next steps

Execution currently has two distinct lifecycle boundaries:

- **Workflow execution:** sequential in-process steps run through `WorkflowRunner`; production workflow-run status is backed by FSM_API. Snapshots are not persisted, there is no distributed queue or cross-process control plane, and retries, compensation, parallel execution, and hard handler termination are not provided.
- **Governed repository work:** `WorkTaskCoordinator` tracks issue/task provenance, bounded attempts, expiring agent leases, audit events, CODE RED incidents, and exact-CI repair decisions. FSM_API `CurrentState` is authoritative; JSONL journals replay the event history into fresh FSM_API handles. Journals survive process restarts on the same host but are not a distributed store.

The governed-work components do not yet select or claim live GitHub issues, create branches/commits through a production adapter, consume complete CiAi evidence packets, dispatch authenticated CI reruns, receive remote callbacks, send external CODE RED notifications, or complete a draft-PR handoff. The HeadlessAi bridge and source adapter compile/test, but a real provider invocation remains unverified. Host-issued capabilities are an authorization boundary, not a sandbox or live GitHub adapter.

The governed task transition mechanics are now FSM_API-backed, with durable replay and signed CODE RED receipt trust preserved. Every lifecycle event invalidates earlier capabilities; `ReviewReady` permits only the evidence-gated `CreateDraftPullRequest` handoff action. The next gates are authenticated CiAi evidence delivery, host-owned repository operations/approval, a real provider smoke test, browser validation of the Pages workbench, and source-derived UML/stale-document checks.

Publication, release, deployment, branch deletion, and merge to `master` remain separate owner-authorized actions.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
