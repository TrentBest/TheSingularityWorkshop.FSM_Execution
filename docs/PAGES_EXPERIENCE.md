# FSM_Execution Pages experience

**Purpose:** introduce Execution as the Workshop's work-control instrument: the place where a request becomes validated work, work acquires bounded authority, trusted evidence determines the outcome, and a person retains consequential approval.

## Opening arrival

The experience begins with a silent, user-paced five-beat Control Deck arrival:

1. **Intent:** a request enters the chamber as explicit, inspectable work.
2. **Heartbeat:** FSM_API supplies the authoritative state of each production workflow run and each governed repository task.
3. **Operational body:** Execution validates work, runs registered steps, and coordinates leases, capabilities, cancellation, and outcomes.
4. **Evidence:** exact CI provenance and bounded policy shape what may advance; human approval remains human.
5. **Invitation:** the visitor enters the workbench to explore the lifecycle and inspect source-backed proof.

The opening has visible **Skip arrival**, **Previous**, **Next beat**, **Enter Control Deck**, and **Replay arrival** controls. A keyboard-visible **Skip to main content** link provides a direct entry to the workbench. Escape dismisses the opening. It does not autoplay, use audio, or auto-advance; essential meaning is present as text. The orbit animation is disabled under `prefers-reduced-motion`. If JavaScript is unavailable, the opening remains hidden and the workbench is still readable.

This is an authored presentation, not an executing workflow. The local workflow-run and governed-task lifecycle labs remain synthetic; both production state mechanisms are separately backed by FSM_API and verified by exact-head CI proof.

## Visitor journey

The fixed-stage workbench is an interactive technical instrument, not a conventional documentation landing page.

1. **Arrival — Work has a lifecycle.** Establish the problem: work needs an inspectable contract, an accountable lifecycle, and a result that is more meaningful than a console message. The first viewport explicitly separates verified workflow behavior, synthetic browser teaching scenarios, and pending composed-runtime integration.
2. **Architecture — One Workshop, clear ownership.** Show Execution beside FSM_API, FSM_COS, FSM_REST, HeadlessAi, CiAi, ServerApp, GUI, and StoryBuilder. Distinguish current adapters from intended connections.
3. **Runtime Handoff — Composition is not execution.** Explain that FSM_COS returns a typed RuntimeAssembly and now supports optional, host-supplied typed provider preparation before bundle loading. Make clear that this composition-time capability seam is not a runtime work-unit or dispatch contract; keep composed execution visibly pending until the domain work-intent contract and downstream handoff are implemented and verified.
4. **Lifecycle Lab — From request to outcome.** Let visitors explore a synthetic sequential workflow and its accepted/running/succeeded/failed/cancelled/timed-out states. Synthetic data must be labelled; it is not a live host.
5. **Verified Proof — State behavior, not a mock.** Demonstrate both production FSM_API-backed lifecycle contracts: per-run workflow state and per-task governed state reconstructed from durable event history. Then link the deterministic C# FSM_API probe and Fox/Sheepdog scenario to exact CI run and generated trace/SVG evidence. These are real scripted executions, not a live game or a generalized repository-agent demo.
6. **Evidence Contract — Trust before transition.** Explain task/candidate/run/attempt binding, immutable evidence, bounded repair decisions, and CODE RED recovery. Explain that both workflow-run and governed-task state mechanics are FSM_API-backed; Execution retains task semantics, lease fencing, attempts, evidence policy, and host authorization.
7. **Approvals — Human authority stays human.** The static Pages surface is not an authenticated Execution host. An approval panel may connect only when served through the trusted same-origin host session; on GitHub Pages it must remain disconnected and cannot approve or reject.
8. **Ownership — The Workshop handoff.** Point to the domain-owned repositories and StoryBuilder's shared narrative archive without implying that a link proves runtime integration.

## Technical truth and visual evidence

- `RuntimeAssembly` is a typed composition result, not an executable-work contract. `IMicroBundle` exposes composition lifecycle (`Load` / `Arbitrate`) and may opt into `IMicroBundlePreparable` for pre-load capability setup. In the current MicroBundleDomain/FSM_COS development-source path, a host-supplied `IMicroBundleProviderResolver` can resolve exact version-pinned typed handles during deterministic preparation before any bundle loads. This is composition-time provider access—not runtime provider dispatch, a work-unit contract, or scheduling semantics. FSM_COS `RuntimeManifestSchedule` validates a bounded, acyclic MicroBundle dependency graph for manifest/load planning; it is not a process scheduler and carries no per-work-unit cadence, priority, or resource-demand policy. `RuntimeAssembly` does not expose that load plan as executable work. Composition/load order remains distinct from runtime scheduling.
- The current workflow path remains `WorkflowDefinition` → sequential `WorkflowRunner` with FSM_API-backed workflow-run state. It is distinct from composed MicroBundle execution.
- The required upstream sequence is MicroBundleDomain #20 → #19 → FSM_COS #48 → FSM_Execution #23 (typed RuntimeAssembly handoff) → FSM_Execution #2 (composed-work scheduling). The workbench labels this as pending integration, not a live adapter.
- The first viewport presents a VERIFIED / SYNTHETIC / PENDING status rail: FSM_API-backed workflow state and deterministic CI proof; synthetic browser lifecycle scenarios; and the not-yet-implemented RuntimeAssembly execution adapter. The label describes verified code behavior, not a claim that a production host is deployed.
- The five-beat arrival is silent and user-paced. Skip, Replay, Previous/Next, Escape dismissal, and reduced-motion behavior are implemented; it is presentation, not execution.
- The local lifecycle simulator uses synthetic scenarios and must say so. Its evidence-to-Blocked action releases the synthetic agent lease; Blocked cannot be reclaimed or requeued. Separate Host stop/fail controls appear only for a lease-free Blocked task and append an explicitly Host-attributed synthetic audit event. They illustrate the production receipt scope but never mint a signature, contact an authenticated host, or authorize a real operation.
- Production workflow-run and governed-task status are read from actual FSM_API handles. The task event journal is replayed into fresh handles on restore; signed CODE RED recovery receipts are re-verified against current host trust. Lease-free Blocked tasks can be resolved only by the distinct signed `HostTaskActionReceipt` contract for Stop/Fail; its issuer/signature are verified, its Host actor event has no agent or lease, and its event/receipt replay is checked on restore. Every later task event invalidates earlier action capabilities, requiring fresh host authorization for the new lifecycle phase. `ReviewReady` is restricted to the single `CreateDraftPullRequest` handoff action; file mutation and CI requests are not authorized in that phase, and draft-PR capabilities cannot be issued before exact evidence reaches `ReviewReady`. Both adapters' guarded edges are covered by exact-head tests.
- The FSM_API probe and Fox/Sheepdog trace/SVG are generated by actual C# execution in CI and are linked to exact revision/run evidence.
- Governed task state transitions are FSM_API-backed through `FsmApiWorkTaskLifecycle`; Execution retains lease, evidence, attempt, and authorization policy. The old Foundry-path PR #32 was not merged wholesale.
- Task journals demonstrate local-filesystem persistence; they do not demonstrate a distributed service.
- CiAi exact-run contracts and local ledgers do not prove a live authenticated callback, artifact pull, or dispatch.
- HeadlessAi adapter builds/tests do not prove a real provider call.
- The approval UI is inert/disconnected on public static Pages. Its refresh control is disabled and no approval API request is made unless a trusted host explicitly opts in with `data-execution-approval-host="enabled"` and supplies its authenticated same-origin session.
- CiAi `development` defines the current workflow-evidence contract as `contractVersion: 1` plus `schema: ciai.workflow-evidence.v1`; its separate diagnostic report remains `ciai.test-results.v1`. The producer contract is source-backed, but the consumer is not yet integrated into FSM_Execution `development`. Required-check identities and observations must be compared with the host-registered set, and workflow trust must be re-evaluated from independently retrieved bytes; serialized trust flags are never authoritative.
- Repository status and provenance must come from the build artifact's exact source/run metadata, not hard-coded marketing claims.

### Current upstream capability refinement (2026-12-10)

The source-backed visitor explanation now includes the typed preparation seam introduced in the current development sources:

- MicroBundleDomain development `af30f943bb227480e4b340647be99374c86237ed` adds portable ontology/version identity and dependency declarations (`IPortableMicroBundle`), exact provider references (`MicroBundleProviderReference`), optional pre-load preparation (`IMicroBundlePreparable` / `IMicroBundlePreparationContext`), and the host-owned resolver contract (`IMicroBundleProviderResolver`).
- FSM_COS development `4e6a3ef9aff439ada39ddc5943cef379d3bf5468` implements deterministic provider preparation before `Load`, validates exact bundle/provider versions, and reports preparation failures as a distinct composition phase. This is available in repository-source or opt-in typed-preparation builds.
- `RuntimeAssembly` still exposes composed bundle instances and composition metadata; it does not expose generic executable work units, runtime scheduling intent, or a scheduler/provider-dispatch queue. The provider preparation seam therefore does not close MicroBundleDomain #19 or FSM_Execution #2.

The visitor should see this as a meaningful step forward in composition capability—not as proof that FSM_Execution can execute arbitrary composed MicroBundles. The pending Runtime Handoff stage remains technically correct.

### Current MicroBundleDomain consumer-scoped provider refinement (2026-12-14)

MicroBundleDomain development has advanced beyond the original provider-ID/reference description. The current source candidate `7737296170ce4f4ff68bd7426074dae6731f3877` includes:

- Version-pinned `MicroBundleProvider` declarations and `MicroBundleProviderReference`.
- Host-owned `IMicroBundleProviderResolver` and optional `IMicroBundlePreparable` preparation lifecycle.
- `MicroBundleRequesterReference`, `IConsumerScopedMicroBundlePreparationContext`, and `IConsumerScopedMicroBundleProviderResolver`, so requester identity is host-derived and provider-handle access can be consumer-scoped.
- The provider catalogue is discovery metadata; the host grant check governs handle access. Invocation-time revocation, expiry, and quotas remain host policy.

This is a meaningful refinement to composition-time provider discovery and preparation, not a generic work-unit or runtime invocation contract. It does not supply effective-capability contribution/arbitration provenance or per-work scheduling intent. FSM_COS #48 remains the downstream preservation gate; do not claim that the consumer-scoped requester/grant context is carried through RuntimeAssembly until that exact source handoff is verified. MicroBundleDomain #20 → #19 → FSM_COS #48 → FSM_Execution #23 (typed RuntimeAssembly handoff) → FSM_Execution #2 (composed-work scheduling) remains the required sequence. The pending Runtime Handoff stage is still technically correct.

## StoryBuilder coordination

**Narrative identity proposal:** *The Execution Control Deck* — the Workshop instrument that turns authorized intent into accountable work. Its stations are Request Intake, Validation, Lease & Capability, Execution, Evidence Observatory, CODE RED Recovery, and Human Review. The visitor sees a task move through these stations while the interface distinguishes live source-backed evidence, deterministic demonstrations, synthetic teaching scenarios, and future host integrations.

StoryBuilder owns the shared universe, chronology, visitor handoffs, and narrative canon. FSM_Execution owns every technical claim, source/test link, status, and artifact. The experience should feel like a control deck in the same Workshop universe while remaining technically honest and usable without audio or motion.

## Accessibility and interaction requirements

- Keep navigation keyboard-operable with visible focus.
- Respect `prefers-reduced-motion`; motion is never required to understand state.
- Provide text equivalents for diagrams, proof traces, and status.
- Preserve responsive layouts and meaningful landmarks/labels.
- Avoid audio autoplay and do not make sound necessary to complete the journey.
- Ensure all panels can be reached without pointer-only interaction.

## Build and publication

- Pushes and pull requests targeting `development` validate fixed-stage HTML, in-page navigation, unique IDs, required sections, and inline JavaScript syntax.
- PR preview builds use per-PR concurrency and replace stale commits; the development publication lane remains serialized and cannot be cancelled by a preview.
- The artifact includes exact `build.json` provenance plus CiAi repository/progress declarations.
- CiAi validates repository and progress contracts during the Pages build.
- The repository owner has authorized automatic publication for qualifying pushes to `development`. Publication occurs only after both the exact-source site/artifact validation and pinned CiAi repository/progress contract workflow succeed; pull requests only build and validate and never deploy.
- The deploy job calls CiAi's reusable workflow pinned to an exact SHA. Manual `workflow_dispatch` with `deploy=true` remains an explicit way to request publication from `development`.

The active `development` Pages source is the Control Deck workbench in `site/index.html`, with a silent, skippable five-beat arrival, fixed-stage domain stations, synthetic lifecycle labs, exact-proof links, composition handoff, evidence boundaries, and an explicitly disconnected static approval panel. It presents both FSM_API-backed production lifecycles: workflow-run state and governed-task state with event-history replay.

The lifecycle station now contains two distinct synthetic labs:

- **Workflow-run simulator:** accept, validate, start, run registered steps, and inspect success/failure/cancellation/timeout outcomes.
- **Governed-task simulator:** Queued → Claimed → Investigating → Implementing → Validating, with bounded attempts, ReviewReady/handoff, RepairRequired, Blocked, CODE RED, lease expiry/reclaim, and the audit-only Claimed → Claimed reclaim event. The simulated host-approval action demonstrates the guarded CODE RED return to Investigating; it does not create a real signature or contact a host.

Both labs are local teaching scenarios. They do not call GitHub, invoke a model, submit work, contact the approval API, or mutate a repository. The static approval panel remains disabled and disconnected on GitHub Pages. Latest applicable Pages validation [Pages validation #91](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49471512014) passed on exact source `40c7207f037e63cdab78ccb13736b1dcd3344a58`: fixed-stage site/navigation/JavaScript validation, exact-source provenance assembly, and CiAi repository/progress/manifest checks all succeeded. The validated `github-pages` artifact is [artifact 16848355204](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/49471512014); its `build.json` binds the artifact to that source revision and workflow run. The deploy job completed as **skipped** because this was an ordinary push under the former manual-only publication policy. The repository owner has now authorized automatic deployment for qualifying pushes to `development`; the workflow is being updated to honor that authorization after the same build and CiAi checks. No public deployment or canonical route is claimed until a deployment run succeeds and the live route is inspected.

A successful Pages workflow proves artifact validation/upload only. It is not a deployment, does not connect the visitor experience to an authenticated Execution host, and does not replace browser testing. The public route remains unverified until an explicitly authorized deployment succeeds and the live site is inspected.
