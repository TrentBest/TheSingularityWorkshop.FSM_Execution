<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Workflow Semantics — Version 1

**Status:** implementation-backed theory for the current Execution runtime. The sequential runner, bounded context, timeout/cancellation behavior, and FSM_API-backed production workflow/task lifecycles passed exact-head [Execution CI run #839](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49468713590) on source `62f8e581a3a838de24bc6f41420ca6f7b62cf25e`; the run completed workflow tests, all project builds, the separate-process FSM_API probe, deterministic Fox/Sheepdog execution twice, and evidence-artifact upload. FSM_API source remains pinned to `7ddfd3d078d6546fe394020975c4a6bf6a5c80b3`. This does not describe persisted workflow manifests, distributed execution, or a general automation engine.

## The execution model

A workflow definition is data. It identifies the workflow, declares schema version 1, and lists ordered steps. Each step names a handler key; it does not contain code. The host registers the operations it is willing to expose through a `WorkflowHandlerRegistry`.

The `WorkflowRunner` remains the single authority for validating and executing sequential steps. `WorkflowExecutionCoordinator` adds the retained Hub-facing lifecycle around that runner: accept a definition, start it once, query an immutable status snapshot, request cancellation, and dispose the coordinator. Its operational run status is backed by FSM_API through `FsmApiWorkflowLifecycle`; Execution does not implement a second mutable run-state graph and does not move step execution into FSM_API.

## Workflow-run state authority

`FsmApiWorkflowLifecycle` creates one uniquely named FSM_API definition and processing group per coordinator. Each accepted run receives its own `FSMHandle` and `WorkflowRunLifecycleContext`. The status returned in `WorkflowRunSnapshot` is read from `FSMHandle.CurrentState`; `RunState` stores timestamps, context, cancellation sources, and results, but no duplicate mutable status.

The guarded transitions are:

| Current | Allowed next state |
|---|---|
| Accepted | Running, Cancelled |
| Running | Succeeded, Failed, Cancelled, TimedOut, Invalid |
| Terminal | None |

The adapter uses process rate `-1` and calls `FsmApi.Interaction.Update` only when Execution requests a transition. The context carries the requested target for one guarded evaluation; the other run handles in the same processing group do not match that request. There is no independent timer or background tick. The current state is read from FSM_API after the update and a mismatch is treated as a rejected transition.

On coordinator disposal, Execution invalidates its own caller-owned context objects, explicitly destroys each handle, and destroys the definition/processing group. `IStateContext.IsValid` is only a computation-eligibility gate; it is not used as a substitute for explicit handle destruction.

```mermaid
stateDiagram-v2
    [*] --> Accepted
    Accepted --> Running
    Accepted --> Cancelled
    Running --> Succeeded
    Running --> Failed
    Running --> Cancelled
    Running --> TimedOut
    Running --> Invalid
    Succeeded --> [*]
    Failed --> [*]
    Cancelled --> [*]
    TimedOut --> [*]
    Invalid --> [*]
```

## Contract rules

1. **Validate before side effects.** Execution checks required workflow identity/name, supported schema version, at least one step, unique step IDs, non-empty handler keys, and registration of every referenced handler before execution starts.
2. **The host owns capabilities.** A definition can name only a handler that the host registered. Registering a handler is an explicit host decision; the workflow does not grant itself filesystem, network, process, or publishing permissions.
3. **Order is semantic.** Version 1 executes steps sequentially in the declared order. It does not infer dependencies or run steps in parallel.
4. **Failure stops the sequence.** The failing step is recorded as failed and later steps are recorded as skipped. Execution does not claim to roll back effects already performed by a handler.
5. **Cancellation is not failure.** A cancellation requested before or during a handler produces a cancelled outcome; remaining steps are skipped. Cancellation is cooperative.
6. **Invalid is not a run failure.** An invalid definition is rejected before any handler invocation and returns validation diagnostics without step results.
7. **Success is explicit.** The workflow result is successful only when every step succeeds.
8. **Errors are conservative by default.** The runtime records the exception type, not the exception message, because handler messages can accidentally contain secrets. A host may separately provide sanitized diagnostics under a deliberate policy.

## Retained execution lifecycle

- `Submit(definition)` accepts a definition but does not execute it. The returned snapshot starts in `Accepted`.
- `StartAsync(runId)` starts an accepted run exactly once without a workflow-level timeout.
- `StartAsync(runId, timeout)` starts an accepted run with an optional positive finite timeout or `Timeout.InfiniteTimeSpan`. A finite timeout requests cooperative cancellation and produces a distinct `TimedOut` result.
- `GetSnapshot(runId)` returns an immutable snapshot with run identity, workflow identity/name, FSM_API-backed lifecycle status, timestamps, and the latest structured result when available.
- `Cancel(runId)` requests cooperative cancellation for a running run, or transitions an accepted-but-not-started run to cancelled. It returns false for an already terminal run.
- `DisposeAsync()` cancels accepted/running work, waits for running handlers to finish, and then explicitly destroys the coordinator's FSM_API handles and definition. Handlers must honor cancellation for disposal to finish promptly.

Lifecycle statuses are `Accepted`, `Running`, `Succeeded`, `Failed`, `Cancelled`, `TimedOut`, and `Invalid`. The final workflow status remains the existing `WorkflowStatus`; the lifecycle enum does not replace or reinterpret step/workflow outcomes. Snapshots are observations, not mutable control objects. A presentation layer may display snapshots and send commands, but it does not own the authoritative state.

## Bounded per-run execution context

The existing runner accepts an optional `WorkflowExecutionContext`; the coordinator accepts the same context when a host submits a run. When supplied, the same run-scoped context is passed to each registered handler in declared order. Existing cancellation-token-only handlers remain supported through the legacy registration overload.

The context carries JSON data only:

- Inputs are cloned when the context is constructed and can be read through `GetInput<T>` / `TryGetInput<T>`.
- Handlers can write outputs once with `SetOutput<T>`; later handlers read them through `GetOutput<T>` / `TryGetOutput<T>`.
- Inputs cannot be replaced by outputs, and duplicate output keys are rejected.
- The combined context is limited to 128 entries, 64 KiB per serialized JSON value, 1 MiB aggregate serialized value bytes, and JSON depth 32. Keys are non-empty, control-free, and at most 128 characters.
- A context is intended for one accepted run. Hosts should create a fresh context for each run; outputs are mutable run state.
- Context values do not select handlers or grant filesystem, network, process, GitHub, CI, or publishing authority. The host-owned registry remains the allowlist of operations.

Context is in-memory only and is not part of durable task or workflow journals. It is not restored after process loss and does not change sequential execution, retries, compensation, or lifecycle semantics. See the [Workflow Execution Context guide](WORKFLOW_EXECUTION_CONTEXT.md) for the API and examples.

## Deliberate limitations

- The definition is currently a typed in-memory object; there is no JSON/YAML or other persisted schema.
- The coordinator retains runs in memory only. It has no durable history, recovery after process loss, or cross-process query/command transport.
- The runtime has no retry, compensation, recovery, parallelism, or cross-process orchestration. Workflow timeouts are cooperative cancellation requests, not hard execution limits.
- A handler may perform external side effects. Validation prevents invocation for an invalid workflow but cannot make successful prior side effects transactional.
- Cancellation and timeout are cooperative: a handler must observe and honor its cancellation token. Execution cannot forcibly stop a handler that ignores it. A timed-out run therefore remains Running until that handler returns.
- When caller cancellation and timeout are both requested before the coordinator commits the terminal state, caller cancellation takes precedence.
- Execution serializes its own calls into the process-global FSM_API registry. Other components sharing that registry must coordinate their own concurrent calls at the host boundary.
- Governed task state is read from each task's FSM_API handle. Execution retains task semantics, leases, attempts, evidence policy, and host authorization; the persistent journal replays validated events into fresh handles and re-verifies signed CODE RED receipts against current host trust.
- Determinism is limited to the runner's declared order and outcome mapping; handler behavior and external systems may be nondeterministic.

## Source and verification

- [Definition contract](../src/Execution.Workflow/WorkflowDefinition.cs)
- [Validation rules](../src/Execution.Workflow/WorkflowValidator.cs)
- [Host capability registry](../src/Execution.Workflow/WorkflowHandlerRegistry.cs)
- [Bounded execution context](../src/Execution.Workflow/WorkflowExecutionContext.cs)
- [Context bounds and cloning tests](../tests/Execution.Workflow.Tests/WorkflowExecutionContextTests.cs)
- [Sequential runner and outcome mapping](../src/Execution.Workflow/WorkflowRunner.cs)
- [Retained lifecycle coordinator](../src/Execution.Workflow/WorkflowExecutionCoordinator.cs)
- [FSM_API workflow lifecycle adapter companion](../src/Execution.Workflow/FsmApiWorkflowLifecycle.md)
- [FSM_API governed-task lifecycle adapter companion](../src/Execution.Workflow/FsmApiWorkTaskLifecycle.md)
- [FSM_API governed-task lifecycle neighborhood](UML/FsmApiWorkTaskLifecycleUML.md)
- [FSM_API lifecycle neighborhood](UML/FsmApiWorkflowLifecycleUML.md)
- [Runner tests](../tests/Execution.Workflow.Tests/WorkflowRunnerTests.cs)
- [Lifecycle tests](../tests/Execution.Workflow.Tests/WorkflowExecutionCoordinatorTests.cs)
- [FSM_API authority tests](../tests/Execution.Workflow.Tests/FsmApiWorkflowLifecycleTests.cs)

Exact-head [CI run #47959644925](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/47959644925) passed 143 tests, all project builds, the separate-process FSM_API probe, repeatable Fox/Sheepdog trace/SVG generation, and artifact upload on `8cd0a4223e2853dfd5cd8bc7a4b46188c0d7c2c5`. The FSM_API source dependency was pinned to `7ddfd3d078d6546fe394020975c4a6bf6a5c80b3`. This evidence proves the tested source-backed contract, not a distributed scheduler or persisted workflow-run recovery.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
