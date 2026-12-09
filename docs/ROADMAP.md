<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# FSM_Execution Roadmap and Readiness

**Inspected implementation:** `development` at `0382bcc45dfa5469f6478b7f64f4cf3aa2ac84c9`. Exact-head [Execution proof #567](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48007046024) passed the workflow runtime tests, project builds, separate-process FSM_API probe, repeatable Fox/Sheepdog scenario, and evidence artifact upload. [Sith Policy run #1376](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48250043905) failed because additional branch refs remain. The most recent Pages artifact validation remains [run #30](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48006711940) on site revision `e0bee854ba14ab3fe2ef177e471bfbb5180cfcde`; its deployment job was skipped and it does not prove the current development revision is deployed. No deployment is claimed.

## Current verified baseline

| Area | Development status | Evidence / boundary |
|---|---|---|
| Sequential workflow runtime | Implemented | Definition, preflight validation, host handler registry, bounded JSON context, sequential outcomes, in-process coordinator |
| FSM_API workflow lifecycle | Implemented and tested | Production coordinator uses actual FSM_API definitions/handles/guards; exact source pin `7ddfd3d`; 143-test exact-head proof |
| FSM_API deterministic proof | Implemented and tested | Separate-process probe and deterministic Fox/Sheepdog trace/SVG |
| Governed task lifecycle | Implemented | Versioned task envelope, Execution-owned legal transitions, bounded attempts, lease fencing, sequenced audit |
| Local durable task state | Implemented | Append-only JSONL task, repair-attempt, and CODE RED incident stores; restart replay and fail-closed journal handling |
| Task capabilities | Implemented | Explicit short-lived grants bound to task/lease/repository/candidate/path/action; not a sandbox |
| Evidence-gated repair decisions | Implemented as policy contract | Exact task/repository/branch/workflow/candidate/run/attempt provenance and bounded attempt/time history |
| CODE RED recovery | Implemented as local trust boundary | Signed host-issued receipt bound to incident and task-event sequence; human authentication/receipt issuance remain host-owned |
| FSM_API task lifecycle | Not yet integrated | Draft PR #32 proposes FSM_API-backed task replay and a host approval gate; not part of development |
| CiAi dispatch intent/reconciliation | Implemented as contracts and local ledgers | Persist-before-dispatch intent, exact run marker and independent run observation; live GitHub adapter not proven |
| CiAi artifact callback | Contract plus partial local receipt/mapping support | Authenticated HTTPS receiver, immutable artifact pull, full producer delivery/receipt vertical still outstanding |
| HeadlessAi turn bridge | Implemented and tested with adapter contract | Lease/provenance checks and durable indeterminate-call suppression; real provider invocation unverified |
| Pages workbench | Fixed-stage workbench and silent five-beat Control Deck arrival exist; latest artifact validation is on prior site revision | [Pages run #30](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48006711940) uploaded the artifact and passed CiAi contracts; deployment skipped. Rebuild and browser-check current site revision before any deployment claim |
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

## Branch inventory — 2026-12-08

The live branch API returned **20 refs**: the required `development` and `master` pair plus **18 additional refs**. The exact list and current open-PR relationship are recorded below. This is an owner-review inventory, not a deletion instruction.

| Additional branch | Open PR / relationship |
|---|---|
| `adp/github-app-host-credentials` | PR #56 head; stacked on PR #50 branch |
| `chore/retire-fsm-foundry-name` | PR #46 head |
| `feature/adp-human-approval-queue` | No matching open PR head found; donor/supersession review required |
| `feature/adp-human-approval-queue-dev` | PR #50 head |
| `feature/autonomous-development-status-projection` | PR #31 head |
| `feature/ciai-capability-gate-reevaluation` | PR #55 head |
| `feature/dependency-admission-dormancy` | PR #44 head; stacked on PR #40 |
| `feature/execution-agent-onboarding-admission` | PR #53 head; base of PR #54 |
| `feature/execution-candidate-onboarding-repository-ops` | PR #54 head |
| `feature/execution-hub-pages-workbench` | PR #48 head |
| `feature/foundry-agent-onboarding-host-integration` | PR #40 head; base of PR #44 |
| `feature/foundry-capability-lifecycle-fence` | PR #34 head |
| `feature/foundry-ciai-report-consumer` | PR #15 head |
| `feature/foundry-codered-fsm-api-lifecycle` | PR #32 head; stacked on PR #29 |
| `feature/foundry-fsm-api-runtime-integration` | PR #29 head; its workflow-run FSM_API integration has been ported to development, so the old draft is a reconciliation item |
| `feature/foundry-host-repository-operation-gate` | PR #26 head |
| `feature/foundry-hub-execution-contract` | PR #19 head |
| `feature/fsm-execution-core-identity-and-theory` | PR #43 head |

The Sith Policy evaluation for this inspected source/site revision, [run #47962956921](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/47962956921), reports `NON-COMPLIANT`: exactly `master` and `development` are required. No branch was renamed, deleted, or merged, and no PR was closed. Before any manual cleanup, inspect each tip's last activity, divergence from development, donor commits, tests/docs, and open-PR dependencies. In particular, do not retire a stacked base while dependent PRs #56, #54, #44, or #32 still rely on it.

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
- [x] Explicit task/lease/candidate/path/action capability grants.
- [x] Exact-provenance repair policy with contiguous attempt history and bounded attempts/time.
- [ ] Move task transition mechanics to FSM_API; preserve signed-receipt recovery and exact journal replay unless a separately reviewed host-approval migration replaces them.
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
- [ ] Refresh the contract inspection ledger against exact current source revisions.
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
- [x] Latest Pages artifact passed validation on the FSM_API-backed source and cinematic site revision.
- [ ] Validate visitor journey in a real browser, including keyboard, reduced-motion, responsive, and accessible navigation.
- [ ] Rebuild the Pages artifact against the current development site source and record exact-revision validation; docs-only CI is not a Pages build.
- [ ] Coordinate canonical roster entry and Workshop entry/exit handoff with StoryBuilder; the current Control Deck coordination brief is tracked in [StoryBuilder #40](https://github.com/TrentBest/StoryBuilder/issues/40).
- [ ] Obtain explicit deployment authorization and inspect the live destination after successful deployment.

### M6 — Release and publication readiness
- [ ] Complete required domain, host, consumer, security, and documentation gates.
- [ ] Pass Sith Policy with only the canonical branch pair.
- [ ] Reconcile open draft PRs and integration dependencies; do not merge stacked PRs out of order.
- [ ] Run package/API/consumer verification against the intended development candidate.
- [ ] Obtain explicit owner approval before NuGet publication, release, Pages deployment, or merge to the published branch.

## Active integration candidates

Open draft PRs are not part of the development baseline merely because they exist. PR #29 proposed FSM_API-backed workflow-run state; its production slice has now been ported into `development` and passed exact-head CI, so that PR is a reconciliation item rather than a reason to merge the old branch. PR #32 remains a candidate for FSM_API-backed task state and a host-owned CODE RED approval gate; it is stacked on the old PR #29 base and must be reconciled against the current `TheSingularityWorkshop.Execution` namespace and signed-receipt compatibility. Other candidates include ADP approval/API and evidence work (#50), exact-SHA admission (#53), candidate-SHA repository-operation gate (#54), CiAi capability-gate reevaluation (#55), and repository-scoped GitHub App host credentials (#56).

Do not merge stacked candidates out of dependency order. Do not treat a green historical workflow run as validation of a later PR head.

## Readiness rule

Readiness is evidence-weighted, not document-weighted. A source file without tests, a test with synthetic adapters, a pinned contract without a live host, a built Pages artifact without browser validation, or a green CI workflow with a failed Sith gate must be reported at its actual level. No release recommendation is made by this roadmap.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
