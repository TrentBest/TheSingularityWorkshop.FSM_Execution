# FsmApiWorkflowLifecycle UML

**Evidence:** source declarations in `src/Execution.Workflow/FsmApiWorkflowLifecycle.cs` and `WorkflowExecutionCoordinator.cs`; exact-head proof run [#47959644925](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/47959644925).

## Type neighborhood

```mermaid
classDiagram
  class WorkflowExecutionCoordinator {
    -FsmApiWorkflowLifecycle _lifecycle
    +Submit(definition, context) WorkflowRunSnapshot
    +StartAsync(runId, timeout) Task~WorkflowResult~
    +Cancel(runId) bool
    +GetSnapshot(runId) WorkflowRunSnapshot
    +DisposeAsync() ValueTask
  }
  class FsmApiWorkflowLifecycle {
    -string _processingGroup
    -string _definitionName
    -Dictionary~Guid, HandleContext~ _runs
    +CreateRun(runId)
    +GetStatus(runId) WorkflowRunStatus
    +Transition(runId, target)
    +Dispose()
  }
  class WorkflowRunLifecycleContext {
    +string Name
    +bool IsValid
    +string RequestedState
  }
  class FSMHandle {
    +string CurrentState
    +IStateContext Context
    +bool IsDestroyed
  }
  class FsmApi {
    +Create.CreateFiniteStateMachine(...)
    +Create.CreateInstance(...)
    +Interaction.Update(group)
    +Interaction.DestroyInstance(handle)
    +Interaction.DestroyFiniteStateMachine(name, group)
  }
  WorkflowExecutionCoordinator --> FsmApiWorkflowLifecycle : owns adapter
  FsmApiWorkflowLifecycle *-- FSMHandle : one per run
  FSMHandle --> WorkflowRunLifecycleContext : caller-owned context
  FsmApiWorkflowLifecycle ..> FsmApi : guarded state transitions
  WorkflowExecutionCoordinator --> WorkflowRunner : sequential async work
```

## Transition authority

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

## Transition sequence

```mermaid
sequenceDiagram
  participant C as WorkflowExecutionCoordinator
  participant L as FsmApiWorkflowLifecycle
  participant A as FSM_API
  C->>L: CreateRun(runId)
  L->>A: CreateInstance(definition, context, group)
  A-->>L: FSMHandle(CurrentState=Accepted)
  C->>L: Transition(runId, Running)
  L->>L: context.RequestedState = Running
  L->>A: Interaction.Update(group)
  A->>A: Evaluate guarded transition for each handle
  A-->>L: Update CurrentState
  L->>L: Verify CurrentState == Running
  C->>C: WorkflowRunner executes ordered async steps
  C->>L: Transition(runId, terminal state)
  L->>A: Interaction.Update(group)
  C->>L: Dispose()
  L->>A: DestroyInstance(handle), DestroyFiniteStateMachine
```

The workflow-run state is FSM_API-backed; the governed repository-task transition policy is not yet migrated. The diagrams do not imply durable workflow-run history, a distributed scheduler, or live GitHub/provider integrations.
