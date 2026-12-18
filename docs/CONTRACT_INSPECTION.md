<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Execution Contract Inspection Ledger

**Inspection date:** 2026-12-17  
**Inspected branch:** `development`  
**Purpose:** Preserve the original contract-discovery notes while tracking the implemented Execution runtime and remaining cross-repository integration gaps. Historical rows below describe the initial 2026-10-23 inspection and must not be read as the current implementation inventory.


## Current implementation and integration boundary (2026-12-15)

The original discovery ledger above is retained as historical context. The implementation now includes two separate FSM_API-backed lifecycle models: sequential workflow runs and governed repository tasks. Execution owns workflow/task semantics, handler invocation, cancellation and cooperative timeout policy, task leases and attempts, capability authorization, evidence-gated decisions, CODE RED recovery policy, and local durable replay. FSM_API owns state definitions, handles, guarded transition evaluation, and processing groups. The workflow runner remains sequential and in-process; task journals are local-host durability, not distributed storage.

The composed MicroBundle path is still a separate, unimplemented integration. MicroBundleDomain #20 is discovery of ontology/layers/provider capabilities and arbitration; #19 remains the scheduling-intent contract; FSM_COS #48 must preserve declarations through `RuntimeAssembly`; FSM_Execution #23 defines the typed RuntimeAssembly handoff; FSM_Execution #2 then owns composed-work scheduling and orchestration. The current provider-preparation refinement is composition-time preparation, not runtime work-unit dispatch. `RuntimeAssembly` and its publish-time dependency/load plan are not an executable queue or scheduler. Do not build an adapter until the upstream contracts and provenance are demonstrably carried through composition.

The latest verified development runtime proof is [run #49477060826](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49477060826) on `1ce0f902fa1179c0d07160d89a77b915edf714e4`; workflow tests, project builds, the separate-process FSM_API probe, deterministic Fox/Sheepdog repeatability, and evidence-artifact upload passed. The PR #63 documentation candidate `0540782232d10032356e0d4a8d34bab937714e16` passed exact-head [Pages validation #107](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49966607158) and [runtime proof #870](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49966606613). [Sith Policy #1732](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49966603432) failed because the live branch topology is not the canonical `development`/`master` pair; this remains an owner-governance gate. Pages validation uploaded an artifact only; deployment was not performed. No branch was deleted, and no public deployment, release, or package publication is claimed.

## Findings from source and project files

| Repository / file | Verified evidence | Implication for Execution |
|---|---|---|
| [FSM_API `FSMBuilder.cs`](https://github.com/TrentBest/FSM_API/blob/master/FSM_API/FSMBuilder.cs) | Fluent `State`, `WithInitialState`, `Transition`, and `BuildDefinition` methods exist. | Use the actual builder API if a prototype demonstrates it fits; do not invent a second FSM syntax first. |
| [FSM_API `IStateContext.cs`](https://github.com/TrentBest/FSM_API/blob/master/FSM_API/IStateContext.cs) | Contexts implement `IContext` and provide mutable `IsValid`. | A Execution execution context must satisfy the actual context contract if bound to FSM_API. |
| [FSM_API `FSMHandle.cs`](https://github.com/TrentBest/FSM_API/blob/master/FSM_API/FSMHandle.cs) | `FSMHandle.Update(...)` steps the instance; `CurrentState` is observable. `TransitionTo` forces transitions. | The executor must deliberately choose and test its stepping semantics. Do not assume the group tick is the only way to advance a handle. |
| [FSM_API `FSM_API.Create.cs`](https://github.com/TrentBest/FSM_API/blob/master/FSM_API/FSM_API.Create.cs) | Definitions and instances are registered through static `FSM_API.Create` methods; creation binds an `IStateContext` and processing group. | Static registry lifetime, naming collisions, cleanup, and repeat-run isolation need explicit prototype tests. |
| [FSM_API project file](https://github.com/TrentBest/FSM_API/blob/master/FSM_API/FSM_API.csproj) | Multi-targets .NET; package ID is `TheSingularityWorkshop.FSM_API`, version shown in source is 1.0.13, with no explicit package references in the project file. | Prefer the published package for a small consumer proof unless a specific test requires source linkage. |
| [FSM_API CI workflow](https://github.com/TrentBest/FSM_API/blob/master/.github/workflows/dotnet.yml) | Builds/tests the solution and packs artifacts; publishing job is gated and currently has an additional false condition. | Execution CI should be independently verifiable; never infer that a green package workflow means Execution is tested. |
| [FSM_COS `FsmCos.cs`](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/master/src/FSM_COS/FsmCos.cs) | `Execute(RuntimeManifest, ...)` resolves versioned MicroBundles, loads them, arbitrates up to a configured limit (default 10), and returns `RuntimeAssembly`; missing bundles, conflicts, cycles, and non-convergence fail. | FSM_COS is a composition subsystem, not a general step runner. Add it only when a workflow actually needs MicroBundle composition. |
| [FSM_COS `RuntimeManifest.cs`](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/master/src/FSM_COS/RuntimeManifest.cs) | Manifest names root MicroBundles and versions, with optional context, load-plan/schedule metadata, and semantic intent. Configuration and artifact location are separate concerns. | Do not overload this manifest with Execution workflow-step semantics. A Execution workflow definition is a distinct contract unless a proven mapping exists. |
| [FSM_COS `RuntimeAssembly.cs`](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/master/src/FSM_COS/RuntimeAssembly.cs) | The assembly exposes loaded MicroBundles, runtime ID, arbitration round index, and optional intent. | Assembly is a handoff result, not a workflow success/result object. |
| [FSM_COS runtime boundary](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/master/docs/RUNTIME_BOUNDARY.md) | Explicitly excludes stepping FSM_API groups, host lifecycle, presentation, networking, and Experience execution. | Preserve this boundary; do not make Execution's responsibilities depend on a false reading of FSM_COS. |
| [FSM_Serialization README](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Serialization/blob/master/README.md) and [theory](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Serialization/blob/master/docs/THEORY.md) | Domain types own semantic representation; package provides binary pack/unpack and stream boundaries, not a universal schema or general object-graph serializer. | Do not assume it serializes arbitrary Execution workflows. Inspect its actual interfaces and define domain-owned representation only after the workflow contract is selected. |
| [ProtocolAi README](https://github.com/TrentBest/TheSingularityWorkshop.ProtocolAi/blob/master/README.md) | Provider-neutral deterministic vocabulary/identity; no model inference, provider SDK, or transport. | Potentially useful for identity resolution, but not a workflow executor or publishing client. |
| [GrammarAi README](https://github.com/TrentBest/TheSingularityWorkshop.GrammarAi/blob/master/README.md) | Defines deterministic grammar structure over externally owned protocol identities. | Potentially useful for structural contracts; not a parser/execution engine by assumption. |
| [AnyApp project](https://github.com/TrentBest/AnyApp/blob/master/AnyApp.csproj) and [startup source](https://github.com/TrentBest/AnyApp/blob/master/MainWindow.xaml.cs) | Windows WPF host references FSM_COS, GUI.WPF, FSM_UserIO, ProtocolAi, and GrammarAi. Startup selects a manifest, composes through FSM_COS, then manifests the result. | AnyApp is a later host candidate, not a suitable first CI dependency because it is Windows/WPF-specific. |
| [AnyApp README](https://github.com/TrentBest/AnyApp/blob/master/README.md) | Host owns Experience selection, execution, presentation, and semantic intent meaning. | Keep Execution's core separate from desktop UI. |
| [WebApp README](https://github.com/TrentBest/TheSingularityWorkshop.WebApp/blob/master/README.md) | Documentation entry point was inspected; implementation source/project and its concrete manifest/host contracts have not yet been verified in this pass. | No claims of Execution/WebApp compatibility until source and tests are read. |

## Important caveats

- The repository README is not proof that every described feature currently runs.
- The public package version and the default-branch source are separate evidence; validate the exact package API in the consuming prototype.
- FSM_API documentation contains different descriptions of process-rate values in different places. The prototype should use an explicitly selected stepping path and tests, rather than rely on a comment alone.
- GitHub Actions is a host/orchestrator boundary; Execution's workflow outcome must be mapped deliberately to process exit status and artifacts.
- The statement above is historical (2026-10-23), not current status. The current development tree contains the sequential `WorkflowDefinition`/`WorkflowRunner` runtime, FSM_API-backed workflow-run and governed-task lifecycles, durable local JSONL task replay (including lease-free evidence-blocked holds), lease/capability fencing, exact-provenance CI repair decisions, CODE RED receipt verification, and a lease-gated HeadlessAi bridge. Their guarantees and limitations are documented in `README.md`, `docs/DOMAIN.md`, `docs/WORKFLOW_SEMANTICS.md`, `docs/WORK_TASK_LIFECYCLE.md`, and the companion lifecycle documents. Exact-head runtime proof is [run #49477060826](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49477060826) on `1ce0f902fa1179c0d07160d89a77b915edf714e4`.

## Historical discovery questions (2026-10-23; superseded by the implementation inventory above)

1. What is the smallest useful workflow contract, and how is it represented without confusing it with the FSM_COS RuntimeManifest?
2. Does the first proof need only an in-process typed contract, or a persisted manifest from day one?
3. What step types are safe and useful without executing arbitrary scripts?
4. What are cancellation, timeout, retry, idempotency, and result-retention semantics?
5. How are FSM_API static definition/instance registries cleaned up between runs?
6. Does the first proof use FSM_API directly, and what tests demonstrate the adapter is a thin wrapper rather than a parallel runtime?
7. Which source-rendering strategy creates readable excerpt images without making an optional article feature a required dependency?
8. Which external publishing destination, if any, should be supported? No provider is selected.

## Current next evidence-producing action

The initial FSM_API workflow prototype has been superseded by the implemented and tested sequential workflow runtime, FSM_API-backed workflow/task lifecycles, and durable local task replay. The next integration proof is not another parallel workflow prototype: it is the selective CiAi V1 evidence-consumer path tracked in issue #52. That work must pin the producer contract, compare the complete required-check identity/observation set with host-registered expectations, independently re-evaluate workflow trust from retrieved bytes, and directly test the acceptance service through the FSM_API-backed task transition—including retry/conflict and crash/restart boundaries. The isolated PR #50 implementation is not yet a safe port base; preserve its useful design while reconciling against current `development`.

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
