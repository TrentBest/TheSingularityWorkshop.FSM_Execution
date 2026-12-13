# FsmApiWorkflowLifecycle — Source Companion

## Purpose

`FsmApiWorkflowLifecycle` is the internal adapter that makes FSM_API the authoritative finite-state engine for retained workflow-run status. It is used by `WorkflowExecutionCoordinator`; it is not a second workflow runner.

## Ownership

- **FSM_API owns:** the workflow-run state definition, live handles, current state, guarded transition evaluation, processing-group updates, and explicit destruction.
- **Execution owns:** workflow meaning, definition validation, asynchronous step execution, cancellation/timeout policy, result mapping, run timestamps, and the caller-owned context lifetime.
- **The host owns:** the coordinator's construction/disposal boundary and any other use of the process-global FSM_API registry.

## Runtime contract

Each coordinator creates a unique definition and processing group. Each accepted run receives a unique FSM_API handle and a `WorkflowRunLifecycleContext`.

| State | Allowed transitions |
|---|---|
| Accepted | Running, Cancelled |
| Running | Succeeded, Failed, Cancelled, TimedOut, Invalid |
| Terminal | None |

The FSM uses process rate `-1`. This means an instance is evaluated on each call to `FsmApi.Interaction.Update(processingGroup)`; it is not an independent wall-clock scheduler. Execution invokes that update only when it requests a state transition.

The adapter temporarily places the requested target state in the run's context. FSM_API's transition guard checks that value. Other handles in the same group have no matching request and remain unchanged. After the update, Execution checks `FSMHandle.CurrentState`; a rejected transition throws instead of silently mutating a parallel status field.

`WorkflowRunSnapshot.Status` is read from the FSM_API handle. `RunState` stores only non-FSM data such as timestamps, result, workflow definition, execution context, cancellation sources, and completion task.

## Lifetime and cleanup

The adapter owns the context objects it creates. On disposal it marks each context invalid, explicitly calls `FsmApi.Interaction.DestroyInstance` for every handle, clears its handle map, and destroys its unique FSM definition if it still exists. `IStateContext.IsValid` is a computation-eligibility flag, not a substitute for unregistering a handle.

The workflow-run and governed-task adapters share `ExecutionFsmApiRegistryGate`, serializing calls made by this Execution assembly into FSM_API's process-global registry. It does not coordinate unrelated consumers of FSM_API in the same process; a host sharing that registry must coordinate those calls at its own boundary.

## Verification

- [Implementation](FsmApiWorkflowLifecycle.cs)
- [Coordinator](WorkflowExecutionCoordinator.cs)
- [Lifecycle tests](../../tests/Execution.Workflow.Tests/FsmApiWorkflowLifecycleTests.cs)
- [Full proof workflow](../../.github/workflows/execution-fsm-api-probe.yml)
- FSM_API source pin: `7ddfd3d078d6546fe394020975c4a6bf6a5c80b3`
- Exact-head Execution proof: [run #47959644925](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/47959644925), 143 tests passed and all builds/proofs passed at `8cd0a4223e2853dfd5cd8bc7a4b46188c0d7c2c5`.

This adapter does not persist workflow-run handles or snapshots across process loss. The governed repository-task lifecycle is a separate state machine and remains Execution-owned until its own FSM_API migration is integrated and tested.
