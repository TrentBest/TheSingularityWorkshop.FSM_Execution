<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# FSM_Execution Roadmap and Readiness

> **Latest exact-head runtime proof:** source `d757400ffe557f3e504324fe66b2b492e1e0fe63`; [runtime proof #811](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49458116546) passed workflow tests, project builds, the separate-process FSM_API probe, deterministic Fox/Sheepdog execution twice, and evidence-artifact upload. This is the latest verified source/docs head at this checkpoint; earlier proof #793 remains historical evidence for its own source SHA. FSM_API remains pinned to `7ddfd3d078d6546fe394020975c4a6bf6a5c80b3`. **Pages artifact:** source `d757400ffe557f3e504324fe66b2b492e1e0fe63`; [Pages validation #87](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49458116923) passed site and CiAi contract validation; artifact `16841202399` uploaded and deployment was skipped. This is not a public deployment. The 2026-12-15 live branch census found 23 refs (only `development` and `master` are canonical). Four superseded lifecycle PRs have been closed; their branches are awaiting owner deletion. No branch has been deleted and no fresh Sith Policy rerun has yet confirmed compliance.
| Area | Development status | Evidence / boundary |
|---|---|---|
| Sequential workflow runtime | Implemented | Definition, preflight validation, host handler registry, bounded JSON context, sequential outcomes, in-process coordinator |
| FSM_API workflow lifecycle | Implemented and tested | Production coordinator uses actual FSM_API definitions/handles/guards; exact source pin `7ddfd3d`; exact-head runtime proof |
| FSM_API deterministic proof | Implemented and tested | Separate-process probe and deterministic Fox/Sheepdog trace/SVG |
| Governed task lifecycle | Implemented and tested | Versioned task envelope, per-task FSM_API handles, bounded attempts, lease fencing, sequenced audit, evidence policy |
| Local durable task state | Implemented | Append-only JSONL task, repair-attempt, and CODE RED incident stores; restart replay and fail-closed journal handling |
| Task capabilities | Implemented and exact-head regression-tested | Short-lived grants bind task/lease/repository/candidate/path/action and captured event sequence; every later lifecycle event invalidates the grant; ReviewReady permits only CreateDraftPullRequest; not a sandbox |
| Evidence-gated repair decisions | Implemented as policy contract | Exact task/repository/branch/workflow/candidate/run/attempt provenance and bounded attempt/time history |
| CODE RED recovery | Implemented as local trust boundary | Signed host-issued receipt bound to incident and task-event sequence; human authentication/receipt issuance remain host-owned |
| FSM_API task lifecycle | Implemented and tested | `FsmApiWorkTaskLifecycle` owns operational task state; JSONL event replay reconstructs handles; signed CODE RED receipts are re-verified against current host trust |
| CiAi dispatch intent/reconciliation | Implemented as contracts and local ledgers | Persist-before-dispatch intent, exact run marker and independent run observation; live GitHub adapter not proven |
| CiAi artifact callback | Contract plus partial local receipt/mapping support | Authenticated HTTPS receiver, immutable artifact pull, full producer delivery/receipt vertical still outstanding |
| HeadlessAi turn bridge | Implemented and tested with adapter contract | Lease/provenance checks and durable indeterminate-call suppression; real provider invocation unverified |
| Pages workbench | Current dual-lifecycle source and two interactive labs validated | [Pages validation #87](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49458116923) passed navigation/fixed-stage/JavaScript validation, exact-source provenance, and CiAi repository/progress/AgentOnboarding checks; artifact uploaded, deploy skipped. Current Runtime Handoff copy also records consumer-scoped provider preparation without claiming runtime dispatch. |
| Source-derived UML | Partial/manual | Selected diagrams exist; new FSM_API lifecycle companion/view added; full type coverage and stale-view detection remain |
| Cross-host integration | Partial | Host contracts exist; full AnyApp/WebPage/ServerApp integration proof remains |

## Milestones

### M0 — Repository identity and governance
- [x] Canonical repository identity is FSM_Execution.
- [x] `development` is the active implementation branch.
- [x] `master` remains the published immutable NuGet state.
- [ ] Reconcile every additional branch with its open PR, donor commits, and replacement work.
- [ ] Owner performs the approved branch cleanup after the exact deletion list is reviewed.
- [ ] Re-run Sith Policy and verify only `development` and `master` remain.

## Branch inventory — 2026-12-14

The live branch API returned **24 refs**: the required `development` and `master` pair plus **22 additional refs**. The exact list and current open-PR relationship are recorded below. This is an owner-review inventory, not a deletion instruction.

| Additional branch | Open PR / relationship |
|---|---|
| `adp/github-app-host-credentials` | PR #56 head; stacked on PR #50 branch |
| `chore/retire-fsm-foundry-name` | PR #46 head |
| `docs/refresh-exact-head-evidence` | PR #57 head |
| `docs/runtime-assembly-execution-boundary` | PR #59 head |
| `feature/adp-human-approval-queue` | No matching open PR head found; donor/supersession review required |
| `feature/adp-human-approval-queue-dev` | PR #50 head |
| `feature/autonomous-development-status-projection` | PR #31 head |
| `feature/ciai-capability-gate-reevaluation` | PR #55 head |
| `feature/dependency-admission-dormancy` | PR #44 head; stacked on PR #40 |
| `feature/execution-agent-onboarding-admission` | PR #53 head; base of PR #54 |
| `feature/execution-candidate-onboarding-repository-ops` | PR #54 head |
| `feature/execution-hub-pages-workbench` | PR #48 head |
| `feature/foundry-agent-onboarding-host-integration` | PR #40 head; base of PR #44 |
| `feature/foundry-capability-lifecycle-fence` | PR #34 head; all-transition fencing and ReviewReady draft-PR-only capability policy are now ported/tested in the current Execution namespace; PR remains open for owner disposition and final tip audit |
| `feature/foundry-ciai-report-consumer` | PR #15 head |
| `feature/foundry-codered-fsm-api-lifecycle` | PR #32 head; stacked on PR #29 |
| `feature/foundry-fsm-api-runtime-integration` | PR #29 head; its workflow-run FSM_API integration has been ported to development, so the old draft is a reconciliation item |
| `feature/foundry-host-repository-operation-gate` | PR #26 head |
| `feature/foundry-hub-execution-contract` | PR #19 head |
| `fix/capability-lifecycle-sequence-fence` | PR #58 head; its three-file all-transition fence delta is now ported and tested on development; PR remains open for owner disposition before any cleanup candidate is considered |
| `pages/execution-control-deck-handoff` | PR #60 head; Control Deck handoff/status rail, lifecycle lab, validator improvements, and PR-preview concurrency are represented in development; PR remains open for owner disposition and final tip audit |
| `feature/fsm-execution-core-identity-and-theory` | PR #43 head |

The latest Sith Policy evaluation, [run #49390495296](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49390495296), reports `NON-COMPLIANT`: 24 refs remain (the required `master` and `development` plus 22 additional refs). No branch was renamed, deleted, or merged, and no PR was closed. No branch was renamed, deleted, or merged, and no PR was closed. Before any manual cleanup, inspect each tip's last activity, divergence from development, donor commits, tests/docs, and open-PR dependencies. In particular, do not retire a stacked base while dependent PRs #56, #54, #44, or #32 still rely on it.

### M1 — Explicit workflow execution
- [x] Versioned data-only workflow definition and full preflight validation.
- [x] Host-owned handler registry and sequential runner.
- [x] Bounded per-run JSON input/output context.
- [x] Structured outcomes, safe diagnostics, cancellation, optional cooperative timeout.
- [x] Retained in-process accept/start/query/cancel/dispose lifecycle.
- [x] FSM_API is authoritative for production workflow-run state; no duplicate mutable status graph in Execution.
- [x] Pin FSM_API development source in CI and verify the exact candidate through the complete proof workflow.
- [ ] Decide whether a reusable host lifecycle service is needed beyond the current in-process adapter.

### M2 — Governed repository-work lifecycle
- [x] Versioned task envelope bound to repository, issue, base SHA, path scope, and attempt budget.
- [x] Legal transitions, lease expiry, fencing tokens, and sequenced audit.
- [x] Local append-only persistence and strict restart replay.
- [x] CODE RED incident records and signed, sequence-bound recovery receipts.
- [x] Explicit task/lease/candidate/path/action capability grants, fenced by every later task event with fresh host authorization required after each transition.
- [x] Exact-provenance repair policy with contiguous attempt history and bounded attempts/time.
- [x] Move task transition mechanics to FSM_API; preserve signed-receipt recovery, exact journal replay, and event-wire compatibility.
- [ ] Complete repository-operation adapter and one-shot human approval composition.
- [ ] Demonstrate crash/restart and indeterminate external-operation reconciliation in a single vertical proof.

### M3 — CiAi evidence and HeadlessAi execution
- [x] Persist dispatch intent before the network boundary.
- [x] Bind trusted workflow identity and candidate identity separately.
- [x] Parse and reconcile exact-run request markers against independent run/attempt observations.
- [x] Lease-gated HeadlessAi invocation and durable at-most-once/indeterminate-call journal.
- [x] Source-pinned HeadlessAi host adapter and manual console composition root build.
- [ ] Complete authenticated artifact-ready ingress and immutable artifact retrieval.
- [ ] Complete CiAi producer publication, authenticated notice delivery, and durable receipt correlation.
- [ ] Provision provider credentials through the host secret boundary and verify one real provider invocation.
- [ ] Prove red → authoritative exact evidence → bounded repair → green → human-reviewable draft-PR handoff with fault injection and restart recovery.
- [ ] Keep live GitHub mutation behind exact candidate, lease, capability, and human approval checks.

### M4 — Domain documentation and source-derived evidence
- [x] Align domain and architecture documents to workflow/task/evidence implementation.
- [x] Document production FSM_API workflow lifecycle, ownership, guarded edges, cleanup, and exact CI evidence.
- [x] Document FSM_API governed-task lifecycle, journal replay, same-state lease-reclaim event, and host-trusted CODE RED receipt verification.
- [x] Record the latest MicroBundleDomain consumer-scoped provider-preparation contracts in the Pages experience; FSM_COS preservation and runtime work-unit scheduling remain open upstream gates.
- [ ] Refresh the contract inspection ledger against exact current source revisions.- [x] Run exact-head CI for all-transition capability fencing, side-effect-free stale-grant rejection, and ReviewReady draft-PR-only authority — [150/150 tests passed](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49148762510).
- [ ] Generate source-derived type inventory and UML with stable symbol/source-span provenance.
- [ ] Add stale-document and stale-diagram validation to CI.
- [ ] Ensure every significant public type has a companion contract and test link.
- [ ] Keep implemented, tested, adapter-contract, draft-PR, planned, and deployed claims distinct.

### M5 — Workshop Pages and StoryBuilder continuity
- [x] Fixed-stage Execution workbench and visitor panels exist in the development tree.
- [x] Silent five-beat Control Deck arrival with Skip, Replay, keyboard Escape dismissal, and reduced-motion behavior.
- [x] Pages artifact contains exact source/workflow/run provenance.
- [x] CiAi repository/progress declarations are validated during the Pages build.
- [x] StoryBuilder canonical roster and destination register include Execution Control Deck; StoryBuilder .NET/Pages validation passed on the roster update.
- [x] Updated dual-lifecycle Control Deck with workflow-run and governed-task simulators, current consumer-scoped provider-boundary explanation, exact provenance, and CiAi contracts passed exact-head validation in [run #84](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49458116923); deployment was skipped.
- [ ] Validate visitor journey in a real browser, including keyboard, reduced-motion, responsive, and accessible navigation.
- [ ] Coordinate canonical roster entry and Workshop entry/exit handoff with StoryBuilder.
- [ ] Obtain explicit deployment authorization and inspect the live destination after successful deployment.

### M6 — Release and publication readiness
- [ ] Complete required domain, host, consumer, security, and documentation gates.
- [ ] Pass Sith Policy with only the canonical branch pair.
- [ ] Reconcile open draft PRs and integration dependencies; do not merge stacked PRs out of order.
- [ ] Run package/API/consumer verification against the intended development candidate.
- [ ] Obtain explicit owner approval before NuGet publication, release, Pages deployment, or merge to the published branch.

## Active integration candidates

Open draft PRs are not part of the development baseline merely because they exist. PR #29 proposed FSM_API-backed workflow-run state; its production slice has now been ported into `development` and passed exact-head CI, so that PR is a reconciliation item rather than a reason to merge the old branch. The useful FSM_API task-state/replay design from PR #32 has been selectively re-derived into `development` against the current `Execution.*` namespace, with the existing signed-receipt trust boundary preserved. PR #32 itself remains an unmerged Foundry-path donor stacked on PR #29 and must not be merged wholesale. Other candidates include ADP approval/API and evidence work (#50), exact-SHA admission (#53), candidate-SHA repository-operation gate (#54), CiAi capability-gate reevaluation (#55), and repository-scoped GitHub App host credentials (#56).

Do not merge stacked candidates out of dependency order. Do not treat a green historical workflow run as validation of a later PR head.

## Readiness rule

Readiness is evidence-weighted, not document-weighted. A source file without tests, a test with synthetic adapters, a pinned contract without a live host, a built Pages artifact without browser validation, or a green CI workflow with a failed Sith gate must be reported at its actual level. No release recommendation is made by this roadmap.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>


## Branch cleanup checkpoint — 2026-12-15

Seven superseded PRs were closed after confirming their content is already represented in the current `development` implementation or current Pages/docs: #29, #32, #34, #46, #48, #58, and #60. The corresponding branches are ready for owner deletion:

- `feature/foundry-fsm-api-runtime-integration`
- `feature/foundry-codered-fsm-api-lifecycle`
- `feature/foundry-capability-lifecycle-fence`
- `fix/capability-lifecycle-sequence-fence`
- `chore/retire-fsm-foundry-name`
- `feature/execution-hub-pages-workbench`
- `pages/execution-control-deck-handoff`

They remain present until explicitly deleted. The live inventory is 23 branches; the target remains exactly `development` and `master`. The Execution Theory document and its twelve-chapter learning path were salvaged from the old identity/theory branch; its implementation snapshot is older than the current source and is not a merge candidate.