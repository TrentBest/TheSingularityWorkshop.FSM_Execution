<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# FSM_Execution Roadmap and Readiness

> **Latest completed runtime proof:** exact-head source `cb653f3c1779a3d3c85345ef5f54802fc94edaa0`; [runtime proof #53266953917](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/53266953917) passed all substantive stages: .NET 10 restore, workflow-runtime and pinned CiAi V1 consumer-boundary tests (**228 passed, 0 failed, 0 skipped**), all project builds, the separate-process FSM_API probe, repeated Fox/Sheepdog execution, and evidence-artifact publication. New retrieval tests prove approved redirect handling, rejection of unapproved redirects and mismatched response URIs, strict media type, exact size/SHA-256, expiry and host registration binding, and durable content-addressed staging. This proves a reusable retrieval/staging boundary only. The HTTP transport remains host-supplied and must disable automatic redirects and enforce DNS/IP destination policy; production ServerApp composition, provider credentials, live artifact retrieval, acknowledgement, and end-to-end ADP execution are not claimed. Existing exact-byte V1 packet acceptance and crash-recovery proofs remain intact. CiAi's producer-owned `CiWorkflowEvidencePacket` remains pinned at `0682429918406a67e577e647b4eaed39c41a8042`. **Pages publication:** [run #117](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/50571220430) deployed the validated artifact to [the public Execution Workbench](https://trentbest.github.io/TheSingularityWorkshop.FSM_Execution/); no site asset changed after that source, so runtime/documentation-only commits do not require a redundant publication. **Sith Policy:** [run #53266953903](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/53266953903) failed closed because the live inventory remains 20 refs: `development`, `master`, and 18 extras. Its evidence refresh was written only to `development`; `master` remains unchanged. No branch was deleted, and NuGet/release behavior remains untouched.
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
| CiAi V1 packet consumer and durable acceptance | Implemented and exact-head tested | CiAi `CiWorkflowEvidencePacket` at `0682429918406a67e577e647b4eaed39c41a8042`; exact-byte JSONL receipt store, canonical parser on replay, durable task/attempt correlation, and host-issued typed `CiWorkflowDefinitionTrustDecision` required for reload and acceptance; [proof #954](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/52451582241), [proof #959](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/52454182961), and [proof #963](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/52648274284). Receipt reload now tests matching current workflow trust, changed workflow content failing closed, and changed required-check registration rejection. Authenticated ingress/artifact retrieval and provider dispatch remain open |
| CiAi artifact callback and retrieval | Notice receipt plus verified pull/staging component implemented and exact-head tested | `CiAiArtifactRetrievalService` binds the manifest to host request registration, validates each redirect hop against registered HTTPS origins, enforces the 16 MiB streaming ceiling, requires exact `application/json`, size, and SHA-256, and durably stages content-addressed bytes before parsing. The transport is host-supplied and must disable automatic redirects and enforce DNS/IP policy. Production ServerApp transport/composition, credentials, live provider retrieval, acknowledgement, and the complete producer delivery vertical remain outstanding |
| HeadlessAi turn bridge | Implemented and tested with adapter contract | Lease/provenance checks and durable indeterminate-call suppression; real provider invocation unverified |
| Pages workbench | Automatically published from qualifying `development` pushes after both gates pass | [Pages run #117](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/50571220430) passed workbench validation and pinned CiAi repository/progress contracts, then deployed the exact-source artifact from `f96b0d0`; [public Workbench](https://trentbest.github.io/TheSingularityWorkshop.FSM_Execution/). Browser acceptance and deeper keyboard/reduced-motion/responsive review remain outstanding. |
| Source-derived UML | Partial/manual | Selected diagrams exist; new FSM_API lifecycle companion/view added; full type coverage and stale-view detection remain |
| Cross-host integration | Partial | Host contracts exist; full AnyApp/WebPage/ServerApp integration proof remains |
| Hermit creative-production lifecycle | Integration not yet demonstrated | [FSM_Execution #62](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/62) tracks a source-backed audit of Hermit/AnyApp creator contracts against the existing workflow/task lifecycle; no Execution-backed Hermit run is claimed |

## Milestones

### M0 — Repository identity and governance
- [x] Canonical repository identity is FSM_Execution.
- [x] `development` is the active implementation branch.
- [x] `master` remains the published immutable NuGet state.
- [ ] Reconcile every additional branch with its open PR, donor commits, and replacement work.
- [ ] Owner performs the approved branch cleanup after the exact deletion list is reviewed.
- [ ] Re-run Sith Policy and verify only `development` and `master` remain.

## Branch inventory — 2026-12-19

The exact-head Sith Policy evaluation [#1768](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/50594188714) checked out `development` at `2e26eef7b6121b218721251d4c240c390e72cf0c` and enumerated **20 refs**: the required `development` and `master` pair plus **18 additional refs**. The 18 are nine existing active PR/dependency lanes, the new PR #63 provenance-refresh branch, and eight no-open-PR cleanup candidates listed below. This is an owner-review inventory, not authorization to delete; no branch has been deleted.

### Active work lanes

| Branch | Open PR / dependency |
|---|---|
| `adp/github-app-host-credentials` | PR #56; stacked on PR #50 |
| `feature/adp-human-approval-queue-dev` | PR #50; base for PR #56 |
| `feature/ciai-capability-gate-reevaluation` | PR #55 |
| `feature/dependency-admission-dormancy` | PR #44; stacked on PR #40 |
| `feature/execution-agent-onboarding-admission` | PR #53; base of PR #54 |
| `feature/execution-candidate-onboarding-repository-ops` | PR #54; depends on PR #53 |
| `feature/foundry-agent-onboarding-host-integration` | PR #40; base of PR #44 |
| `feature/foundry-ciai-report-consumer` | PR #15 |
| `feature/foundry-host-repository-operation-gate` | PR #26 |
| `work/refresh-execution-proof-provenance` | PR #63; draft documentation/provenance candidate, not merged |

### Ready for owner deletion

| Branch | Disposition |
|---|---|
| `chore/retire-fsm-foundry-name` | PR #46 closed; current docs already use FSM_Execution identity |
| `docs/runtime-assembly-execution-boundary` | PR #59 closed; handoff document salvaged into development |
| `feature/adp-human-approval-queue` | No open PR; older approval-queue snapshot superseded by PR #50 branch; theory docs and identity guard salvaged |
| `feature/autonomous-development-status-projection` | PR #31 closed; read-only projection and host-action support incorporated |
| `feature/execution-hub-pages-workbench` | PR #48 closed; superseded by current Control Deck |
| `feature/foundry-hub-execution-contract` | PR #19 closed; host-facing workflow interface incorporated |
| `feature/fsm-execution-core-identity-and-theory` | PR #43 closed; theory docs salvaged; implementation snapshot older than development |
| `pages/execution-control-deck-handoff` | PR #60 closed; Runtime Handoff station already present in current Pages |

Four earlier lifecycle branches have now disappeared from the live branch list: `feature/foundry-fsm-api-runtime-integration`, `feature/foundry-codered-fsm-api-lifecycle`, `feature/foundry-capability-lifecycle-fence`, and `fix/capability-lifecycle-sequence-fence`. I did not delete them.

The [Sith Policy workflow](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/workflows/sith-policy.yml) remains non-compliant: run [#1757](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/50571260604) found 20 refs, not the required two. Preserve the stacked dependencies: PR #56 on #50, PR #44 on #40, and PR #54 on #53. PR #63 is also an open draft candidate. Reconcile or close each dependent PR before the owner retires its base; no deletion has been performed.
### M1 — Explicit workflow execution
- [x] Versioned data-only workflow definition and full preflight validation.
- [x] Host-owned handler registry and sequential runner.
- [x] Bounded per-run JSON input/output context.
- [x] Structured outcomes, safe diagnostics, cancellation, optional cooperative timeout.
- [x] Retained in-process accept/start/query/cancel/dispose lifecycle.
- [x] Host-facing `IWorkflowExecutionCoordinator` contract exposes the existing lifecycle without adding transport, persistence, scheduling, or authorization.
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
- [x] Versioned read-only autonomous-development status projection validates task event history, lease state, CI/evidence provenance, approval receipts, and signed host-action events without exposing action capabilities.
- [ ] Demonstrate crash/restart and indeterminate external-operation reconciliation in a single vertical proof.

### M3 — CiAi evidence and HeadlessAi execution
- [x] Persist dispatch intent before the network boundary.
- [x] Bind trusted workflow identity and candidate identity separately.
- [x] Parse and reconcile exact-run request markers against independent run/attempt observations; repeated observations coalesce only when immutable provenance agrees, retaining the earliest valid local observation time; mismatched provenance is excluded and multiple distinct exact runs remain ambiguous.
- [x] Lease-gated HeadlessAi invocation and durable at-most-once/indeterminate-call journal.
- [x] Source-pinned HeadlessAi host adapter and manual console composition root build.
- [x] Pin and consume CiAi's producer-owned V1 evidence packet source; verify contract identity, schema rejection, and exact packet digest at the consumer boundary in CI.
- [x] Add durable exact-byte packet acceptance/replay through the existing evidence/task lifecycle; canonical producer parsing, host-issued typed workflow-trust decision, and current required-check binding validation are required on reload/acceptance (proofs #954, #957, and #959).
- [ ] Complete immutable artifact retrieval after authenticated notice receipt: host-registered HTTPS origins; redirect-safe transport (no unvalidated automatic redirects); bounded streaming with a hard byte ceiling; exact manifest size and SHA-256 verification; expiry and provider/artifact identity binding; durable staging before evidence parsing. The notice receipt alone is not artifact-content proof.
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
- [x] Updated dual-lifecycle Control Deck with workflow-run and governed-task simulators, current consumer-scoped provider-boundary explanation, exact provenance, and CiAi contracts passed exact-head validation in [run #84](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49471512014); deployment was skipped.
- [ ] Validate visitor journey in a real browser, including keyboard, reduced-motion, responsive, and accessible navigation.
- [ ] Coordinate canonical roster entry and Workshop entry/exit handoff with StoryBuilder.
- [x] Obtain explicit owner authorization for automatic publication from qualifying `development` pushes; first gated deployment succeeded in Pages run #117.
- [ ] Inspect the live destination in a real browser, including keyboard, reduced-motion, responsive, and accessible navigation.

### M6 — Release and publication readiness
- [ ] Complete required domain, host, consumer, security, and documentation gates.
- [ ] Pass Sith Policy with only the canonical branch pair.
- [ ] Reconcile open draft PRs and integration dependencies; do not merge stacked PRs out of order.
- [ ] Run package/API/consumer verification against the intended development candidate.
- [ ] Obtain explicit owner approval before NuGet publication, release, or merge to the published branch. Pages publication is separately authorized only for qualifying `development` pushes after its validation gates pass.

## Hermit creative-production lifecycle integration

Hermit now has a neighboring creator workflow that can produce structured drafts and SURPS campaign proposals, preserve model/tool provenance, and exercise exact-revision review, rights assertion, host authorization, private CreatorNetwork publication, and independent local-node read-back. AnyApp owns the first trusted local creative host and its authenticated HeadlessAi generation route. Those capabilities do **not** establish that a Hermit creative-production run is submitted to or governed by FSM_Execution.

[FSM_Execution issue #62](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/62) is the integration register. Its first deliverable is a source-backed mapping of Hermit's creator workflow and production journal, AnyApp's host composition, and the existing `IWorkflowExecutionCoordinator` / governed-task contracts. Prefer existing interfaces; add no parallel publisher or content DTO unless the audit proves a real gap. Execution remains responsible for host-neutral lifecycle, bounded authority, cancellation, audit, and evidence—not creative authorship, provider credentials, StoryBuilder canon, rights decisions, or publication.

The current status is therefore: **Hermit content authoring and private CreatorNetwork handoff are demonstrated in deterministic local integration tests; live-provider creation and Execution-governed creative lifecycle integration are not yet demonstrated.** Keep those proof levels separate in documentation and Pages.

## Active integration candidates

Open draft PRs are not part of the development baseline merely because they exist. PR #29 proposed FSM_API-backed workflow-run state; its production slice has now been ported into `development` and passed exact-head CI, so that PR is a reconciliation item rather than a reason to merge the old branch. The useful FSM_API task-state/replay design from PR #32 has been selectively re-derived into `development` against the current `Execution.*` namespace, with the existing signed-receipt trust boundary preserved. PR #32 itself remains an unmerged Foundry-path donor stacked on PR #29 and must not be merged wholesale. Other candidates include ADP approval/API and evidence work (#50), exact-SHA admission (#53), candidate-SHA repository-operation gate (#54), CiAi capability-gate reevaluation (#55), and repository-scoped GitHub App host credentials (#56).

Do not merge stacked candidates out of dependency order. Do not treat a green historical workflow run as validation of a later PR head.

## Readiness rule

Readiness is evidence-weighted, not document-weighted. A source file without tests, a test with synthetic adapters, a pinned contract without a live host, a built Pages artifact without browser validation, or a green CI workflow with a failed Sith gate must be reported at its actual level. No release recommendation is made by this roadmap.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>


## Branch cleanup checkpoint — 2026-12-19

The latest Sith Policy run confirms 20 refs total: the canonical `development` / `master` pair plus 18 extras. The active PR branches are tracked above, including PR #63; eight additional refs remain no-open-PR cleanup candidates. Their disposition must be reconciled against all donor commits and dependent PRs before the owner deletes anything. Keep stacked dependencies intact until dependents are reconciled: #56/#50, #44/#40, and #54/#53. Target state remains exactly `development` and `master`; no branch was deleted by this agent.
