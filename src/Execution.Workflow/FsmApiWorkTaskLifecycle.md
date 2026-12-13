# FSM_API Governed-Task Lifecycle Adapter

## Purpose

`FsmApiWorkTaskLifecycle` is the state-mechanics adapter for governed repository tasks. It gives each `WorkTaskCoordinator` a uniquely named FSM_API definition and processing group, then creates one `FSMHandle` and `WorkTaskLifecycleContext` per task.

The handle's `CurrentState` is the authoritative task status. Execution does not keep a parallel mutable status property or a second coordinator-owned transition table.

## Ownership

- **FSM_API owns:** finite-state definition, task handles, guarded transition evaluation, processing-group updates, and handle/definition destruction.
- **WorkTaskCoordinator owns:** task envelope validation, leases and fencing tokens, attempts, event provenance, evidence-gated decisions, recovery authorization, and immutable snapshots.
- **PersistentWorkTaskCoordinator / JsonlWorkTaskStore own:** local append-only persistence, event validation, and deterministic replay.
- **The host owns:** human authentication, issuer trust configuration, signature verification implementation, credentials, and external repository operations.

This is state-mechanics integration, not a distributed queue, scheduler, OS sandbox, GitHub adapter, or repository executor.

## Lifecycle definition

The production definition is created with process rate `-1`. Execution explicitly requests an update after setting the target state in that task's context. The guard accepts only the requested target for that context. Other handles in the same processing group have no requested target and remain unchanged.

| Current state | Allowed next states |
|---|---|
| `Queued` | `Claimed` |
| `Claimed` | `Investigating`, `Blocked`, `CodeRed`, `HandedOff`, `Stopped`, `Failed` |
| `Investigating` | `Implementing`, `Blocked`, `CodeRed`, `Stopped`, `Failed`, `Claimed` |
| `Implementing` | `Validating`, `Blocked`, `CodeRed`, `Stopped`, `Failed`, `Claimed` |
| `Validating` | `RepairRequired`, `ReviewReady`, `Blocked`, `CodeRed`, `Stopped`, `Failed`, `Claimed` |
| `RepairRequired` | `Implementing`, `Blocked`, `CodeRed`, `Stopped`, `Failed`, `Claimed` |
| `Blocked` | `Claimed`, `Stopped`, `Failed` |
| `CodeRed` | `Investigating` (approved-recovery guard), `Blocked`, `Stopped`, `Failed` |
| `ReviewReady` | `HandedOff`, `Stopped` |
| `HandedOff`, `Stopped`, `Failed` | No outgoing transitions |

Two important distinctions:

1. `Claimed` → `Claimed` is not an FSM transition. It is an append-only audit event recording a legitimate lease reclaim after expiry. The FSM handle already remains in `Claimed`; the new lease receives a new fencing token.
2. `CodeRed` → `Investigating` exists in the FSM definition but is guarded by `AllowApprovedRecovery`. Only the CODE RED recovery path can set that context flag, after validating the host-issued signed receipt. An expired CODE RED lease cannot be reclaimed to bypass this gate. `ReviewReady` is also not reclaimable; it is reserved for human handoff or stop.

`ReviewReady` and `RepairRequired` are not ordinary `Transition` targets. `ApplyRepairDecision` computes them from exact task/repository/branch/workflow/candidate/run/attempt evidence and bounded attempt/time history before requesting the FSM_API transition.

## Durable replay

`JsonlWorkTaskStore.ValidateSnapshot` checks event continuity, lease identity, attempt counts, receipt metadata, and transition legality. Transition legality is probed through the same FSM_API definition and cached; the store does not maintain a separate allowed-edge table.

On restore:

1. Validate the complete snapshot and event history.
2. Re-verify each persisted CODE RED recovery receipt using the current host trust configuration.
3. Create a fresh task handle in `Queued`.
4. Replay each event through FSM_API in sequence.
5. Treat the `Claimed` → `Claimed` lease-reclaim audit event as a lease event, not an FSM transition.
6. Verify the replayed `CurrentState` equals the durable snapshot status.
7. Destroy the partially restored handle if replay fails.

A receipt trusted under a previous or missing host configuration cannot silently authorize recovery on restart. The full signed receipt remains in the append-only event so the current host can independently verify its signature.

The JSONL journal is local-filesystem durability. It does not provide multi-process locking, distributed claims, or cross-file atomicity with the incident and repair-attempt journals.

## Cleanup and concurrency

Both Execution lifecycle adapters share `ExecutionFsmApiRegistryGate`, so workflow-run and governed-task definitions/handles serialize access to FSM_API's process-global registry. A coordinator's disposal destroys every task handle and its finite-state definition. `PersistentWorkTaskCoordinator.Dispose` forwards cleanup to the underlying coordinator; failed startup replay also disposes already-created handles.

Other, unrelated consumers of FSM_API in the same process must coordinate with this shared gate at their host boundary.

## Verification

The exact-head proof on `c4794b987b7b22d0064b5cedfdeaeaa8858e84b7`, [run #49144021648](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49144021648), passed all 147 workflow tests, all project builds, the separate-process FSM_API probe, repeatable Fox/Sheepdog evidence, and artifact upload.

Focused tests include:

- `WorkTaskCoordinatorTests`: replay into a fresh FSM_API handle, same-state transition rejection, expired lease reclaim, and CODE RED lease fencing.
- `JsonlWorkTaskStoreTests`: event-history validation, persistent restart, same-state `Claimed` audit replay, and fail-closed persistence.
- `CodeRedRecoveryAuthorizationTests`: receipt signature verification, single-use recovery, restart replay, and rejection when the current host verifier does not trust the persisted signature.

The proof does not establish live GitHub operations, a real host identity provider, distributed lease arbitration, or Pages deployment.
