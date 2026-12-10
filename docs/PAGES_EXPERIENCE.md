# FSM_Execution Pages experience

**Purpose:** introduce Execution as the Workshop's work-control instrument: the place where a request becomes validated work, work acquires bounded authority, trusted evidence determines the outcome, and a person retains consequential approval.

## Opening arrival

The experience begins with a silent, user-paced five-beat Control Deck arrival:

1. **Intent:** a request enters the chamber as explicit, inspectable work.
2. **Heartbeat:** FSM_API supplies the authoritative state of each production workflow run.
3. **Operational body:** Execution validates work, runs registered steps, and coordinates leases, capabilities, cancellation, and outcomes.
4. **Evidence:** exact CI provenance and bounded policy shape what may advance; human approval remains human.
5. **Invitation:** the visitor enters the workbench to explore the lifecycle and inspect source-backed proof.

The opening has visible **Skip arrival**, **Previous**, **Next beat**, **Enter Control Deck**, and **Replay arrival** controls. Escape dismisses the opening. It does not autoplay, use audio, or auto-advance; essential meaning is present as text. The orbit animation is disabled under `prefers-reduced-motion`. If JavaScript is unavailable, the opening remains hidden and the workbench is still readable.

This is an authored presentation, not an executing workflow. The local lifecycle lab remains synthetic; production workflow-run state is separately backed by FSM_API and verified by the exact-head CI proof.

## Visitor journey

The fixed-stage workbench is an interactive technical instrument, not a conventional documentation landing page.

1. **Arrival — Work has a lifecycle.** Establish the problem: work needs an inspectable contract, an accountable lifecycle, and a result that is more meaningful than a console message. The first viewport explicitly separates verified workflow behavior, synthetic browser teaching scenarios, and pending composed-runtime integration.
2. **Architecture — One Workshop, clear ownership.** Show Execution beside FSM_API, FSM_COS, FSM_REST, HeadlessAi, CiAi, ServerApp, GUI, and StoryBuilder. Distinguish current adapters from intended connections.
3. **Runtime Handoff — Composition is not execution.** Explain that FSM_COS returns a typed RuntimeAssembly, while the current MicroBundle contract still lacks generic executable work units and scheduling intent. Show the upstream sequence and keep it visibly pending until all owners implement and verify their contracts.
4. **Lifecycle Lab — From request to outcome.** Let visitors explore a synthetic sequential workflow and its accepted/running/succeeded/failed/cancelled/timed-out states. Synthetic data must be labelled; it is not a live host.
5. **Verified Proof — State behavior, not a mock.** Demonstrate the production workflow coordinator's FSM_API-backed lifecycle contract, then link the deterministic C# FSM_API probe and Fox/Sheepdog scenario to exact CI run and generated trace/SVG evidence. These are real scripted executions, not a live game or a generalized repository-agent demo.
6. **Evidence Contract — Trust before transition.** Explain task/candidate/run/attempt binding, immutable evidence, bounded repair decisions, and CODE RED recovery. Clearly distinguish the FSM_API-backed workflow-run lifecycle from the still-Execution-owned governed-task transition policy.
7. **Approvals — Human authority stays human.** The static Pages surface is not an authenticated Execution host. An approval panel may connect only when served through the trusted same-origin host session; on GitHub Pages it must remain disconnected and cannot approve or reject.
8. **Ownership — The Workshop handoff.** Point to the domain-owned repositories and StoryBuilder's shared narrative archive without implying that a link proves runtime integration.

## Technical truth and visual evidence

- `RuntimeAssembly` is a typed composition result, not an executable-work contract. The current `IMicroBundle` contract exposes composition lifecycle (`Load` / `Arbitrate`), not generic execution/tick callbacks; provider identifiers and composition/load order are not scheduler semantics.
- The current workflow path remains `WorkflowDefinition` → sequential `WorkflowRunner` with FSM_API-backed workflow-run state. It is distinct from composed MicroBundle execution.
- The required upstream sequence is MicroBundleDomain #20 → #19 → FSM_COS #48 → FSM_Execution #2. The workbench labels this as pending integration, not a live adapter.
- The first viewport presents a VERIFIED / SYNTHETIC / PENDING status rail: FSM_API-backed workflow state and deterministic CI proof; synthetic browser lifecycle scenarios; and the not-yet-implemented RuntimeAssembly execution adapter. The label describes verified code behavior, not a claim that a production host is deployed.
- The five-beat arrival is silent and user-paced. Skip, Replay, Previous/Next, Escape dismissal, and reduced-motion behavior are implemented; it is presentation, not execution.
- The local lifecycle simulator uses synthetic scenarios and must say so.
- Production workflow-run status is read from an actual FSM_API handle. The adapter's source and guarded edges are documented and covered by exact-head tests.
- The FSM_API probe and Fox/Sheepdog trace/SVG are generated by actual C# execution in CI and are linked to exact revision/run evidence.
- Governed task transitions are still enforced by Execution's own transition policy; the FSM_API-backed task lifecycle is a separate unmerged candidate.
- Task journals demonstrate local-filesystem persistence; they do not demonstrate a distributed service.
- CiAi exact-run contracts and local ledgers do not prove a live authenticated callback, artifact pull, or dispatch.
- HeadlessAi adapter builds/tests do not prove a real provider call.
- The approval UI is inert/disconnected on public static Pages unless a trusted authenticated host session is present.
- Repository status and provenance must come from the build artifact's exact source/run metadata, not hard-coded marketing claims.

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
- PR preview builds use per-PR concurrency and replace stale commits; the development/manual publication lane remains serialized and cannot be cancelled by a preview.
- The artifact includes exact `build.json` provenance plus CiAi repository/progress declarations.
- CiAi validates repository and progress contracts during the Pages build.
- Publication requires a manual `workflow_dispatch` on `development` with explicit `deploy=true`.
- The deploy job calls CiAi's reusable workflow pinned to an exact SHA.

The current development source baseline is `0382bcc45dfa5469f6478b7f64f4cf3aa2ac84c9`. Exact-head [Execution proof run #572](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48255883804) passed the workflow tests, all project builds, separate-process FSM_API probe, repeatable Fox/Sheepdog execution, and evidence-artifact upload on documentation-only PR head `69d2c591ec13069df2946288d168d408ae9933d3`. The prior baseline Pages artifact [run #30](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/48006711940) belongs to older site revision `e0bee854ba14ab3fe2ef177e471bfbb5180cfcde`; it passed validation and CiAi contract checks, but deployment was skipped. The current Control Deck candidate is [PR #60](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/pull/60); its exact-head Pages checks validate navigation, required sections, unique IDs, JavaScript syntax, source provenance, and CiAi repository/progress contracts, then upload the artifact. The deployment job is skipped; no public deployment or canonical route is claimed.

A successful Pages workflow proves artifact validation/upload only. It is not a deployment, does not connect the visitor experience to an authenticated Execution host, and does not replace browser testing. The public route remains unverified until an explicitly authorized deployment succeeds and the live site is inspected.
