# FSM_API Governed-Task Lifecycle — Type Neighborhood

**Source:** `src/Execution.Workflow/FsmApiWorkTaskLifecycle.cs`, `WorkTaskCoordinator.cs`, `JsonlWorkTaskStore.cs`, and `PersistentWorkTaskCoordinator.cs` on `development`.  
**Verification:** exact-head [runtime proof #49144021648](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49144021648) on source revision `c4794b987b7b22d0064b5cedfdeaeaa8858e84b7`.  
**Status:** source-grounded implementation view; not generated output.

## Ownership neighborhood

```mermaid
flowchart TB
  Host[Trusted host<br/>human identity + issuer trust]
  Persistent[PersistentWorkTaskCoordinator]
  Store[JsonlWorkTaskStore<br/>append-only event snapshots]
  Coordinator[WorkTaskCoordinator<br/>task semantics + lease/evidence policy]
  Lifecycle[FsmApiWorkTaskLifecycle<br/>state mechanics adapter]
  Context[WorkTaskLifecycleContext<br/>requested state + recovery guard]
  Handle[FSMHandle<br/>CurrentState authoritative]
  Api[FSM_API definition + processing group]
  Receipt[Signed CODE RED recovery receipt]
  Attempts[Repair-attempt journal + decision policy]
  Host -->|verifies receipt| Coordinator
  Receipt -->|bound to task + incident sequence| Coordinator
  Persistent --> Coordinator
  Persistent --> Store
  Store -->|validated event replay| Coordinator
  Coordinator -->|Create / Transition / GetStatus| Lifecycle
  Coordinator -->|evidence decision| Attempts
  Lifecycle -->|creates per-task context| Context
  Lifecycle -->|creates / updates / destroys| Handle
  Lifecycle -->|builds guarded definition| Api
  Handle -->|CurrentState| Coordinator
  Host -->|issuer trust configuration| Persistent
```

Execution owns the meaning and authorization around task changes. FSM_API owns the finite-state mechanics and the current operational state. The host owns human authentication and the verifier implementation. The local journal owns durable event history, not a second live status authority.

## State lifecycle

```mermaid
stateDiagram-v2
  [*] --> Queued
  Queued --> Claimed
  Claimed --> Investigating
  Claimed --> Blocked
  Claimed --> CodeRed
  Claimed --> HandedOff
  Claimed --> Stopped
  Claimed --> Failed
  Investigating --> Implementing
  Investigating --> Blocked
  Investigating --> CodeRed
  Investigating --> Stopped
  Investigating --> Failed
  Investigating --> Claimed: expired eligible lease
  Implementing --> Validating
  Implementing --> Blocked
  Implementing --> CodeRed
  Implementing --> Stopped
  Implementing --> Failed
  Implementing --> Claimed: expired eligible lease
  Validating --> ReviewReady: exact evidence success
  Validating --> RepairRequired: actionable failure within budget
  Validating --> Blocked: incomplete / exhausted / ambiguous
  Validating --> CodeRed
  Validating --> Stopped
  Validating --> Failed
  Validating --> Claimed: expired eligible lease
  RepairRequired --> Implementing
  RepairRequired --> Blocked
  RepairRequired --> CodeRed
  RepairRequired --> Stopped
  RepairRequired --> Failed
  RepairRequired --> Claimed: expired eligible lease
  Blocked --> Claimed: when lease remains reclaimable
  Blocked --> Stopped
  Blocked --> Failed
  CodeRed --> Investigating: host-trusted signed receipt
  CodeRed --> Blocked
  CodeRed --> Stopped
  CodeRed --> Failed
  ReviewReady --> HandedOff
  ReviewReady --> Stopped
  HandedOff --> [*]
  Stopped --> [*]
  Failed --> [*]
```

The diagram shows state semantics, not a scheduling promise. The actual transition edges are declared in `FsmApiWorkTaskLifecycle` and evaluated by FSM_API. The following are deliberately not FSM transitions:

- An expired `Claimed` lease can be reassigned with a new token and append a `Claimed` → `Claimed` audit event; the handle remains in `Claimed`.
- `CodeRed` and `ReviewReady` cannot be reclaimed after lease expiry.
- `CodeRed` → `Investigating` is guarded by a host-approved signed receipt.
- `ReviewReady` and `RepairRequired` are reached only through `ApplyRepairDecision`, after exact evidence and attempt/time policy evaluation.
- Ordinary transition calls cannot request a same-state transition.

## Durable restore sequence

```mermaid
sequenceDiagram
  participant Host
  participant Persistent as PersistentWorkTaskCoordinator
  participant Store as JsonlWorkTaskStore
  participant Coordinator as WorkTaskCoordinator
  participant Lifecycle as FsmApiWorkTaskLifecycle
  participant FSM as FSM_API

  Host->>Persistent: construct(store, receiptVerifier)
  Persistent->>Store: GetAll()
  Store-->>Persistent: validated task snapshots
  loop each snapshot
    Persistent->>Coordinator: Restore(snapshot)
    Coordinator->>Store: ValidateSnapshot(snapshot)
    Coordinator->>Host: verify persisted receipt issuer/signature
    Coordinator->>Lifecycle: CreateTask(taskId)
    Lifecycle->>FSM: create handle in Queued
    loop each durable event
      Coordinator->>Lifecycle: Transition(event.Current)
      Lifecycle->>FSM: guarded Update(processingGroup)
    end
    Coordinator->>FSM: read CurrentState
    FSM-->>Coordinator: replayed status
    Coordinator-->>Persistent: restored snapshot
  end
  Persistent-->>Host: ready for new work
```

If receipt trust or replay fails, the partially restored handle is destroyed and startup fails closed. The adapter disposes all task handles and its definition when the coordinator is disposed.

## Test traceability

- [WorkTaskCoordinatorTests](../../tests/Execution.Workflow.Tests/WorkTaskCoordinatorTests.cs) — FSM_API replay, same-state rejection, expired lease reclaim, CODE RED fencing.
- [JsonlWorkTaskStoreTests](../../tests/Execution.Workflow.Tests/JsonlWorkTaskStoreTests.cs) — journal validation and restart replay.
- [CodeRedRecoveryAuthorizationTests](../../tests/Execution.Workflow.Tests/CodeRedRecoveryAuthorizationTests.cs) — signature trust, single-use recovery, and restore verification.

See also the [source companion](../../src/Execution.Workflow/FsmApiWorkTaskLifecycle.md) and [architecture](../ARCHITECTURE.md).
