# FSM_Execution Pages experience

**Purpose:** give Execution a diegetic workbench within the Workshop story. Execution is the host-neutral work-control boundary: it validates explicit work before side effects, coordinates workflow lifecycle, and reports authoritative outcomes.

## Experience design

The workbench is a fixed-stage navigator rather than a long landing-page scroll. Its panels cover:
- the Workshop system map and ownership boundaries;
- a local synthetic workflow-lifecycle simulator;
- the real, deterministic FSM_API fox/sheepdog proof;
- the documented Execution–CiAi CODE RED evidence contract;
- the human approval queue and its host/session boundary.

The lifecycle simulator is synthetic. The fox/sheepdog trace and SVG are generated from a real C# run. The CODE RED evidence receiver and remote artifact transport are not represented as live. The approval panel uses a same-origin authenticated host API; on GitHub Pages it remains disconnected and cannot approve or reject anything.

## Ownership

- Execution owns workflow lifecycle, task claims/leases, correlation, cancellation, status, bounded orchestration, audit, handoff, and authoritative outcomes.
- FSM_API owns finite-state mechanics used by the deterministic proof.
- FSM_COS owns MicroBundle composition and RuntimeAssembly; Execution does not recompose an assembly.
- HeadlessAi owns provider-neutral model invocation; it does not own Execution lifecycle or repository mutation.
- CiAi owns exact-run CI evidence and deterministic policy; it does not grant repository capabilities.
- ServerApp/host adapters own credentials, authenticated sessions, network dispatch, and concrete repository operations.
- StoryBuilder owns the ecosystem narrative, chronology, and visitor handoffs.

## Build and publication

- Pushes and pull requests targeting `development` validate the fixed-stage HTML, in-page navigation, and inline JavaScript syntax.
- The artifact includes exact `build.json` provenance and the CiAi repository/progress declarations.
- CiAi validates the repository manifest and weighted progress declaration.
- Publication requires a manual `workflow_dispatch` on `development` with explicit `deploy=true`.
- The deploy job calls CiAi's reusable workflow pinned to `1f47f5b2a3e806ba0ab70fcc2d5ca53e48bdabdf`.

The Pages build is not a deployment and does not connect the static visitor experience to an authenticated Execution host. The public route remains unverified until a separately authorized deployment succeeds and the live site is inspected.

## CiAi declarations

The manifest records the FSM_API NuGet package used by the deterministic proof and the pinned CiAi Pages/validation workflow. It does not infer direct runtime dependencies from architecture diagrams or future integrations.

The progress declaration intentionally leaves completion unassessed until each workstream is reviewed against exact source and test evidence.

## Local verification

```sh
python3 site/validate.py
```

The separate .NET CI workflows remain authoritative for the executable FSM_API proof, workflow tests, and host integration builds.
